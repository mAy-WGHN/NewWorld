using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using Portal.Core.Logbook;
using Portal.Core.OfficeHours;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;

namespace Portal.Infrastructure.OfficeHours;

/// <summary>
/// The notifications of the office hours (decision 54), sent as <c>SendNotification</c> through the outbox in the same transaction as the change. InApp and a
/// generic push, <b>no data</b> (no topic, no note, no number): the template only says that there is something, the link leads to the page. The id is derived
/// from what happened, so a redelivery is not shown twice.
/// </summary>
public sealed class OfficeHourNotifier(Outbox<PortalDbContext> outbox, TimeProvider time)
{
    public const string Requested = "portal.officehours-requested.team";
    public const string Confirmed = "portal.officehours-confirmed.requester";
    public const string Declined = "portal.officehours-declined.requester";
    public const string Taken = "portal.officehours-taken.requester";
    public const string CancelledByRequester = "portal.officehours-cancelled.team";
    public const string CancelledByTeam = "portal.officehours-cancelled.requester";
    public const string Unanswered = "portal.officehours-unanswered.team";
    public const string DayBefore = "portal.officehours-reminder.participant";

    public bool Send(string template, string key, IEnumerable<Guid> recipients, Guid correlation, string link, Guid? except = null)
    {
        var to = recipients.Where(r => r != except).Distinct().ToList();
        if (to.Count == 0)
        {
            return false;
        }

        var now = time.GetUtcNow();
        outbox.Send(new SendNotification(
            Guid.CreateVersion7(now), correlation, now, new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{template}:{key}"))[..16]), to, template,
            new Dictionary<string, string>(), [NotificationChannel.InApp, NotificationChannel.Push], link));
        return true;
    }
}

/// <summary>
/// Who is in a team, who answers a topic and which slots can be asked for (decision 54). The team of a department are the people with its role (copy of the roles
/// of Access); a topic with persons is answered by them (if they are in the team), otherwise by the whole team.
/// </summary>
public sealed class OfficeHourService(PortalDbContext db, LogbookOptions options)
{
    public TimeZoneInfo Zone => options.Zone;

    public async Task<IReadOnlySet<Guid>> TeamAsync(OfficeHourDepartmentRecord department, CancellationToken cancellationToken) =>
        (await db.PersonRoles.AsNoTracking().ToListAsync(cancellationToken)).Where(r => r.Roles.Contains(department.RoleName, StringComparer.Ordinal)).Select(r => r.EmployeeId).ToHashSet();

    public async Task<IReadOnlyList<Guid>> ResponsibleAsync(OfficeHourDepartmentRecord department, OfficeHourTopicRecord topic, CancellationToken cancellationToken)
    {
        var team = await TeamAsync(department, cancellationToken);
        var persons = await db.OfficeHourTopicPersons.AsNoTracking().Where(p => p.TopicId == topic.Id).Select(p => p.EmployeeId).ToListAsync(cancellationToken);
        return [.. (persons.Count > 0 ? persons.Where(team.Contains) : team).Order()];
    }

    /// <summary>Who of the responsible people is in on a date (not away for the topic).</summary>
    public async Task<IReadOnlyList<Guid>> PresentAsync(OfficeHourDepartmentRecord department, OfficeHourTopicRecord topic, DateOnly date, CancellationToken cancellationToken)
    {
        var responsible = await ResponsibleAsync(department, topic, cancellationToken);
        var away = await AwayOfAsync(responsible, cancellationToken);
        return OfficeHourSlots.Present(responsible, date, topic.Id, away);
    }

    private async Task<List<OfficeHourAway>> AwayOfAsync(IReadOnlyList<Guid> people, CancellationToken cancellationToken) =>
        [.. (await db.OfficeHourAway.AsNoTracking().Where(a => people.Contains(a.EmployeeId)).ToListAsync(cancellationToken)).Select(a => new OfficeHourAway(a.EmployeeId, a.From, a.To, a.TopicId))];

    /// <summary>The slots of a topic between two local dates that can still be asked for: not cancelled, somebody responsible is in, no confirmed request yet, far enough ahead.</summary>
    public async Task<IReadOnlyList<(Guid RuleId, DateTimeOffset Start, DateTimeOffset End)>> SlotsAsync(
        OfficeHourDepartmentRecord department, OfficeHourTopicRecord topic, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rules = await db.OfficeHourRules.AsNoTracking().Where(r => r.DepartmentId == department.Id && r.TopicId == topic.Id && r.IsActive).ToListAsync(cancellationToken);
        if (rules.Count == 0)
        {
            return [];
        }

        var ruleIds = rules.Select(r => r.Id).ToList();
        var cancelled = (await db.OfficeHourCancelled.AsNoTracking().Where(c => ruleIds.Contains(c.RuleId)).ToListAsync(cancellationToken)).Select(c => (c.RuleId, c.Date)).ToHashSet();
        var taken = (await db.OfficeHourRequests.AsNoTracking().Where(r => ruleIds.Contains(r.RuleId) && r.Status == OfficeHourRequestStatus.Confirmed).Select(r => new { r.RuleId, r.SlotStart }).ToListAsync(cancellationToken))
            .Select(r => (r.RuleId, r.SlotStart)).ToHashSet();
        var responsible = await ResponsibleAsync(department, topic, cancellationToken);
        var away = await AwayOfAsync(responsible, cancellationToken);

        var result = new List<(Guid, DateTimeOffset, DateTimeOffset)>();
        foreach (var rule in rules)
        {
            foreach (var date in OfficeHourDates.Dates(rule.StartDate, rule.ToRecurrence(), from, to))
            {
                if (cancelled.Contains((rule.Id, date)) || OfficeHourSlots.Present(responsible, date, topic.Id, away).Count == 0)
                {
                    continue;
                }

                foreach (var (start, end) in OfficeHourSlots.Slots(date, rule.StartTime, rule.EndTime, rule.SlotMinutes, Zone))
                {
                    if (!taken.Contains((rule.Id, start)) && OfficeHourSlots.CanRequest(start, now))
                    {
                        result.Add((rule.Id, start, end));
                    }
                }
            }
        }

        return [.. result.OrderBy(s => s.Item2)];
    }

    public DateOnly LocalDate(DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, Zone).DateTime);
}

/// <summary>
/// Every hour (one round per instance at a time): tells the team at the latest 48 hours before an appointment about a request that is still unanswered, reminds the
/// person who asked and the one who confirmed the day before (from 08:00 local time), and deletes old requests (90 days after the appointment).
/// Logs counts and the type of an error only.
/// </summary>
public sealed partial class OfficeHourBackgroundService(IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<OfficeHourBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "portal.office-hours";
    private static readonly TimeSpan TeamNotice = TimeSpan.FromHours(48);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var held = await locks.TryAcquireAsync(LockName, cancellationToken);
            if (held is null)
            {
                return;
            }

            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            var service = scope.ServiceProvider.GetRequiredService<OfficeHourService>();
            var notifier = scope.ServiceProvider.GetRequiredService<OfficeHourNotifier>();
            var now = time.GetUtcNow();
            var local = TimeZoneInfo.ConvertTime(now, service.Zone);
            var sent = 0;

            // unanswered requests: the team is told at the latest 48 hours before
            var due = await db.OfficeHourRequests.Where(r => r.Status == OfficeHourRequestStatus.Requested && r.TeamReminderSentAt == null && r.SlotStart > now && r.SlotStart - TeamNotice <= now).ToListAsync(cancellationToken);
            foreach (var request in due)
            {
                var department = await db.OfficeHourDepartments.FirstAsync(d => d.Id == request.DepartmentId, cancellationToken);
                var topic = await db.OfficeHourTopics.FirstAsync(t => t.Id == request.TopicId, cancellationToken);
                var present = await service.PresentAsync(department, topic, service.LocalDate(request.SlotStart), cancellationToken);
                if (notifier.Send(OfficeHourNotifier.Unanswered, $"{request.Id}", present, request.Id, "/office-hours/team"))
                {
                    request.TeamReminderSentAt = now;
                    sent++;
                }
            }

            // the day before (from 08:00 local time): the person who asked and the one who confirmed
            if (TimeOnly.FromDateTime(local.DateTime) >= new TimeOnly(8, 0))
            {
                var tomorrow = DateOnly.FromDateTime(local.DateTime).AddDays(1);
                var confirmed = await db.OfficeHourRequests.Where(r => r.Status == OfficeHourRequestStatus.Confirmed && r.DayReminderSentAt == null && r.SlotStart > now && r.SlotStart <= now.AddDays(2)).ToListAsync(cancellationToken);
                foreach (var request in confirmed.Where(r => service.LocalDate(r.SlotStart) <= tomorrow))
                {
                    if (notifier.Send(OfficeHourNotifier.DayBefore, $"{request.Id}", [request.RequesterId, request.ConfirmedBy ?? Guid.Empty], request.Id, "/office-hours"))
                    {
                        request.DayReminderSentAt = now;
                        sent++;
                    }
                }
            }

            var old = await db.OfficeHourRequests.Where(r => r.SlotEnd < now - Retention).ExecuteDeleteAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            if (sent > 0 || old > 0)
            {
                LogRound(sent, old);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Office hours: {Sent} notifications sent, {Deleted} old requests deleted")]
    private partial void LogRound(int sent, int deleted);

    [LoggerMessage(Level = LogLevel.Error, Message = "Office hours failed ({ErrorType})")]
    private partial void LogFailed(string errorType);
}
