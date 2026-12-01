using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using Portal.Core;
using Portal.Core.ItChecks;
using Shared.Authorization;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;

namespace Portal.Infrastructure.ItChecks;

/// <summary>
/// The monthly IT security check of the Head Office (decision 57): one confirmation per person and calendar month. <see cref="Scan"/> and <see cref="Updates"/> are what the person
/// confirms; the two screenshots are files (<see cref="ScanImageId"/>, <see cref="UpdatesImageId"/>). A confirmation that needs attention (<see cref="ItCheckRules.NeedsAttention"/>) is
/// <see cref="Review"/> = <c>Open</c> until the IT marks it as done. Class 2: never on the bus, not in the audit log, goes with the person on erasure.
/// </summary>
public sealed class ItCheckRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }
    public DateOnly Month { get; set; }
    public ItScanResult Scan { get; set; }
    public ItUpdateResult Updates { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public Guid ScanImageId { get; set; }
    public Guid UpdatesImageId { get; set; }
    public ItReviewState Review { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }

    /// <summary>The IT changed what the person confirmed (results or note): when, so that the person and the report can say so.</summary>
    public DateTimeOffset? EditedByItAt { get; set; }
}

/// <summary>A screenshot: first uploaded by a person, <see cref="UsedAt"/> set when a confirmation takes it. Only the person and the IT can look at it.</summary>
public sealed class ItCheckImageRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Extension { get; set; }
    public Guid UploadedBy { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>The settings of the IT (one row): whether reminders run (off until switched on), the day they begin and the due day of the month.</summary>
public sealed class ItCheckSettingsRecord
{
    public int Id { get; set; } = 1;
    public bool Enabled { get; set; }
    public int ReminderDay { get; set; } = 1;
    public int DueDay { get; set; } = 10;

    public ItCheckSettings ToSettings() => new(Enabled, ReminderDay, DueDay);
}

/// <summary>A reminder that went out for a person and a month (<see cref="Key"/> is the index in <see cref="ItCheckRules.ReminderDates"/>), so nothing is sent twice.</summary>
public sealed class ItCheckReminderRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }
    public DateOnly Month { get; set; }
    public int Key { get; set; }
    public DateTimeOffset SentAt { get; set; }
}

/// <summary>Screenshots as files in one folder (<c>Portal:ItChecks:ImagePath</c>, outside the application folder), named by id and extension.</summary>
public interface IItCheckImageStorage
{
    Task SaveAsync(Guid id, string extension, Stream content, CancellationToken cancellationToken);

    /// <returns>The content, or <c>null</c> if there is no such file.</returns>
    Stream? Open(Guid id, string extension);

    void Delete(Guid id, string extension);
}

public sealed class FileSystemItCheckImageStorage(string root) : IItCheckImageStorage
{
    private string PathFor(Guid id, string extension) => Path.Combine(root, $"{id}.{extension}");

    public async Task SaveAsync(Guid id, string extension, Stream content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        await using var target = File.Create(PathFor(id, extension));
        await content.CopyToAsync(target, cancellationToken);
    }

    public Stream? Open(Guid id, string extension)
    {
        var path = PathFor(id, extension);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
    }

    public void Delete(Guid id, string extension)
    {
        var path = PathFor(id, extension);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

/// <summary>
/// The notifications of the IT check (decision 57), sent as <c>SendNotification</c> through the outbox in the same transaction as the change: InApp and a generic
/// push, <b>no data</b>. Who takes part and who is the IT follows the privileges (the copy of the permissions from Access).
/// </summary>
public sealed class ItCheckNotifier(Outbox<PortalDbContext> outbox, IPermissionCache permissions, TimeProvider time)
{
    public const string Reminder = "portal.itcheck-reminder.employee";
    public const string Attention = "portal.itcheck-attention.it";

    /// <summary>Everybody who has to confirm each month: the holders of <c>itcheck:submit</c>.</summary>
    public IReadOnlyList<Guid> Participants() => HoldersOf(PortalPrivileges.ItCheckSubmit);

    /// <summary>The IT: the holders of <c>itcheck:manage</c>.</summary>
    public IReadOnlyList<Guid> It() => HoldersOf(PortalPrivileges.ItCheckManage);

    private IReadOnlyList<Guid> HoldersOf(string privilege) => [.. permissions.All().Where(s => s.Privileges.ContainsKey(privilege)).Select(s => s.EmployeeId).Distinct().Order()];

    public bool ReminderTo(Guid employeeId, DateOnly month, int key) =>
        Send(Reminder, $"{employeeId}:{month:yyyy-MM}:{key}", [employeeId], Guid.Empty, employeeId, "/it-check");

    /// <summary>"Needs attention": the IT is told (not the person who reported it, if that is the IT itself).</summary>
    public bool AttentionTo(Guid checkId, DateTimeOffset submittedAt, Guid actor) =>
        Send(Attention, $"{checkId}:{submittedAt.UtcTicks}", It(), actor, checkId, "/it-check/manage");

    private bool Send(string template, string key, IEnumerable<Guid> recipients, Guid actor, Guid correlation, string link)
    {
        var to = recipients.Where(r => r != actor || actor == Guid.Empty).Distinct().ToList();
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

/// <summary>Reminders, the clean-up of old data and the access to the settings (decision 57).</summary>
public sealed class ItCheckService(PortalDbContext db, ItCheckNotifier notifier, IItCheckImageStorage storage, IConfiguration configuration, TimeProvider clock)
{
    private static readonly TimeOnly EarliestTime = new(8, 0);

    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>How long confirmations and screenshots are kept: 13 months unless <c>Portal:ItChecks:RetentionMonths</c> says otherwise.</summary>
    public int RetentionMonths => int.TryParse(configuration["Portal:ItChecks:RetentionMonths"], out var months) && months > 0 ? months : 13;

    public async Task<ItCheckSettingsRecord> GetSettingsAsync(CancellationToken cancellationToken) =>
        await db.ItCheckSettings.FirstOrDefaultAsync(cancellationToken) ?? new ItCheckSettingsRecord();

    /// <summary>The people who have to confirm: the holders of the right who have not left.</summary>
    public async Task<IReadOnlyList<Guid>> ParticipantsAsync(CancellationToken cancellationToken)
    {
        var holders = notifier.Participants();
        var left = (await db.People.AsNoTracking().Where(p => holders.Contains(p.EmployeeId) && p.ExitDate != null && p.ExitDate <= Today).Select(p => p.EmployeeId).ToListAsync(cancellationToken)).ToHashSet();
        return [.. holders.Where(h => !left.Contains(h))];
    }

    /// <summary>Sends the reminder that is due today to everybody who has not confirmed this month. Returns how many people were reminded.</summary>
    public async Task<int> RunRemindersAsync(CancellationToken cancellationToken)
    {
        var settings = (await GetSettingsAsync(cancellationToken)).ToSettings();
        var local = clock.GetLocalNow();
        if (!settings.Enabled || TimeOnly.FromDateTime(local.DateTime) < EarliestTime)
        {
            return 0;
        }

        var today = DateOnly.FromDateTime(local.DateTime);
        var month = ItCheckRules.MonthOf(today);
        var participants = await ParticipantsAsync(cancellationToken);
        var done = (await db.ItChecks.AsNoTracking().Where(c => c.Month == month).Select(c => c.EmployeeId).ToListAsync(cancellationToken)).ToHashSet();
        var sent = (await db.ItCheckReminders.AsNoTracking().Where(r => r.Month == month).ToListAsync(cancellationToken)).ToLookup(r => r.EmployeeId);
        var now = clock.GetUtcNow();
        var count = 0;
        foreach (var person in participants.Where(p => !done.Contains(p)))
        {
            if (ItCheckRules.ReminderDue(month, settings, today, [.. sent[person].Select(r => r.Key)]) is { } key && notifier.ReminderTo(person, month, key))
            {
                db.ItCheckReminders.Add(new ItCheckReminderRecord { EmployeeId = person, Month = month, Key = key, SentAt = now });
                count++;
            }
        }

        if (count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return count;
    }

    /// <summary>Deletes confirmations (with their screenshots and reminders) that are older than the retention, and screenshots that were uploaded but never used.</summary>
    public async Task<int> RunCleanupAsync(CancellationToken cancellationToken)
    {
        var cutoff = ItCheckRules.MonthOf(Today).AddMonths(-RetentionMonths);
        var old = await db.ItChecks.Where(c => c.Month < cutoff).ToListAsync(cancellationToken);
        var imageIds = old.SelectMany(c => new[] { c.ScanImageId, c.UpdatesImageId }).ToList();
        var orphanCutoff = clock.GetUtcNow().AddDays(-2);
        var images = await db.ItCheckImages.Where(i => imageIds.Contains(i.Id) || (i.UsedAt == null && i.UploadedAt < orphanCutoff)).ToListAsync(cancellationToken);
        if (old.Count == 0 && images.Count == 0)
        {
            return 0;
        }

        db.ItChecks.RemoveRange(old);
        db.ItCheckImages.RemoveRange(images);
        await db.ItCheckReminders.Where(r => r.Month < cutoff).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var image in images)
        {
            storage.Delete(image.Id, image.Extension);
        }

        return old.Count + images.Count;
    }
}

/// <summary>Every hour (one round per instance at a time) sends the reminders of the IT check and cleans up old data. Logs counts and the type of an error only.</summary>
public sealed partial class ItCheckBackgroundService(IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<ItCheckBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "portal.it-checks";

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
            var service = scope.ServiceProvider.GetRequiredService<ItCheckService>();
            var reminded = await service.RunRemindersAsync(cancellationToken);
            var cleaned = await service.RunCleanupAsync(cancellationToken);
            if (reminded > 0 || cleaned > 0)
            {
                LogRound(reminded, cleaned);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "IT check: {Reminded} reminders sent, {Cleaned} old items deleted")]
    private partial void LogRound(int reminded, int cleaned);

    [LoggerMessage(Level = LogLevel.Error, Message = "IT check round failed ({ErrorType})")]
    private partial void LogFailed(string errorType);
}
