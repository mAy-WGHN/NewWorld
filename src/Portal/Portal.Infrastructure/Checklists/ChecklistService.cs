using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using Portal.Core;
using Portal.Core.Checklists;
using Portal.Infrastructure.Messaging;
using Shared.Authorization;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;

namespace Portal.Infrastructure.Checklists;

/// <summary>
/// The notifications of the on- and offboarding lists (decision 53), sent as <c>SendNotification</c> through the outbox in the same transaction as the change.
/// InApp and a generic push, <b>no data</b>: the template only says that tasks are waiting, the link leads to the list of the person's tasks.
/// </summary>
public sealed class ChecklistNotifier(Outbox<PortalDbContext> outbox, IPermissionCache permissions, TimeProvider time)
{
    public const string Created = "portal.checklist-created.responsible";
    public const string Due = "portal.checklist-due.responsible";

    /// <summary>The store managers of a store: those who hold the write privilege of the Berichtsheft for exactly this store (not everybody with it everywhere).</summary>
    public IReadOnlyList<Guid> StoreManagersOf(Guid storeId) =>
        [.. permissions.All()
            .Where(s => s.Privileges.TryGetValue(PortalPrivileges.LogbookWrite, out var reach) && !reach.Unrestricted && reach.StoreIds.Contains(storeId))
            .Select(s => s.EmployeeId)
            .Order()];

    public bool Send(string template, string key, IEnumerable<Guid> recipients, Guid correlation)
    {
        var to = recipients.Distinct().ToList();
        if (to.Count == 0)
        {
            return false;
        }

        var now = time.GetUtcNow();
        outbox.Send(new SendNotification(
            Guid.CreateVersion7(now), correlation, now, new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{template}:{key}"))[..16]), to, template,
            new Dictionary<string, string>(), [NotificationChannel.InApp, NotificationChannel.Push], "/tasks"));
        return true;
    }
}

/// <summary>
/// Creates the on- and offboarding lists and keeps them up to date (decision 53): from the templates when a person's entry or exit date is there (automatically only
/// from the start date of the administration on, otherwise by hand), moves the due dates when the date changes, and tells the responsible people once when a point
/// is due. Who is responsible: the members of a group of the portal, or the store managers of the person's main store.
/// </summary>
public sealed class ChecklistService(PortalDbContext db, ChecklistNotifier notifier, TimeProvider clock)
{
    private static readonly TimeOnly EarliestReminder = new(8, 0);

    public async Task<ChecklistSettingsRecord> GetSettingsAsync(CancellationToken cancellationToken) =>
        await db.ChecklistSettings.FirstOrDefaultAsync(cancellationToken) ?? new ChecklistSettingsRecord();

    /// <summary>The people who take care of a point of the list of a person with this main store.</summary>
    public IReadOnlyList<Guid> Responsible(ChecklistItemRecord item, Guid? homeStoreId, IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> groups) =>
        item.Responsible switch
        {
            ChecklistResponsible.Group when item.GroupId is { } id && groups.TryGetValue(id, out var members) => [.. members],
            ChecklistResponsible.StoreManager when homeStoreId is { } store => notifier.StoreManagersOf(store),
            _ => [],
        };

    /// <summary>The members of every active group: the ones added by hand and everybody who has the role the group follows.</summary>
    public async Task<Dictionary<Guid, IReadOnlySet<Guid>>> ActiveGroupsAsync(CancellationToken cancellationToken)
    {
        var groups = await db.ChecklistGroups.AsNoTracking().Include(g => g.Members).Where(g => g.IsActive).ToListAsync(cancellationToken);
        var roleHolders = (await db.PersonRoles.AsNoTracking().ToListAsync(cancellationToken)).Where(r => r.Roles.Length > 0).ToList();
        return groups.ToDictionary(
            g => g.Id,
            g => (IReadOnlySet<Guid>)g.Members.Select(m => m.EmployeeId)
                .Concat(g.RoleName is { } role ? roleHolders.Where(r => r.Roles.Contains(role, StringComparer.Ordinal)).Select(r => r.EmployeeId) : [])
                .ToHashSet());
    }

    /// <summary>
    /// Starts the list of a kind for a person with the active points of the template and tells the responsible people. <c>null</c> if the template has no points
    /// (an empty list would only be noise). The caller saves.
    /// </summary>
    public async Task<ChecklistRecord?> StartAsync(PersonRecord person, ChecklistKind kind, DateOnly reference, CancellationToken cancellationToken)
    {
        var template = await db.ChecklistTemplateItems.AsNoTracking().Where(i => i.Kind == kind).OrderBy(i => i.Position).ThenBy(i => i.Id).ToListAsync(cancellationToken);
        if (template.Count == 0)
        {
            return null;
        }

        var list = new ChecklistRecord { EmployeeId = person.EmployeeId, Kind = kind, ReferenceDate = reference, CreatedAt = clock.GetUtcNow() };
        var position = 0;
        foreach (var t in template)
        {
            list.Items.Add(new ChecklistItemRecord
            {
                ChecklistId = list.Id, Position = position++, Title = t.Title, Description = t.Description, Responsible = t.Responsible, GroupId = t.GroupId,
                DueOffsetDays = t.DueOffsetDays, DueOn = ChecklistRules.DueOn(reference, t.DueOffsetDays),
            });
        }

        db.Checklists.Add(list);
        var groups = await ActiveGroupsAsync(cancellationToken);
        notifier.Send(ChecklistNotifier.Created, $"{list.Id}", list.Items.SelectMany(i => Responsible(i, person.HomeStoreId, groups)), list.Id);
        return list;
    }

    /// <summary>One round of the background service. Returns how many lists were made and how many due notices went out.</summary>
    public async Task<(int Created, int Notified)> RunAutomaticAsync(CancellationToken cancellationToken)
    {
        var local = clock.GetLocalNow();
        var today = DateOnly.FromDateTime(local.DateTime);
        var settings = await GetSettingsAsync(cancellationToken);
        var people = await db.People.AsNoTracking().ToListAsync(cancellationToken);
        var lists = await db.Checklists.Include(c => c.Items).ToListAsync(cancellationToken);
        var created = 0;

        if (settings.AutoFrom is not null)
        {
            foreach (var person in people)
            {
                foreach (var kind in new[] { ChecklistKind.Onboarding, ChecklistKind.Offboarding })
                {
                    var has = lists.Any(l => l.EmployeeId == person.EmployeeId && l.Kind == kind);
                    if (ChecklistRules.AutomaticReference(kind, person.EntryDate, person.ExitDate, settings.AutoFrom, has, today) is { } reference
                        && await StartAsync(person, kind, reference, cancellationToken) is { } list)
                    {
                        lists.Add(list);
                        created++;
                    }
                }
            }
        }

        // the entry or exit date moved: the open points move with it (done points keep their date)
        foreach (var list in lists)
        {
            var person = people.FirstOrDefault(p => p.EmployeeId == list.EmployeeId);
            var reference = list.Kind == ChecklistKind.Onboarding ? person?.EntryDate : person?.ExitDate;
            if (reference is { } date && date != list.ReferenceDate)
            {
                list.ReferenceDate = date;
                foreach (var item in list.Items.Where(i => i.State == ChecklistItemState.Open))
                {
                    item.DueOn = ChecklistRules.DueOn(date, item.DueOffsetDays);
                    item.DueNotifiedAt = null;
                }
            }
        }

        var notified = 0;
        if (TimeOnly.FromDateTime(local.DateTime) >= EarliestReminder)
        {
            var groups = await ActiveGroupsAsync(cancellationToken);
            var now = clock.GetUtcNow();
            foreach (var list in lists)
            {
                var due = list.Items.Where(i => i.State == ChecklistItemState.Open && i.DueOn <= today && i.DueNotifiedAt is null).ToList();
                if (due.Count == 0)
                {
                    continue;
                }

                var home = people.FirstOrDefault(p => p.EmployeeId == list.EmployeeId)?.HomeStoreId;
                if (notifier.Send(ChecklistNotifier.Due, $"{list.Id}:{today:yyyy-MM-dd}", due.SelectMany(i => Responsible(i, home, groups)), list.Id))
                {
                    foreach (var item in due)
                    {
                        item.DueNotifiedAt = now;
                    }

                    notified++;
                }
            }
        }

        if (created > 0 || notified > 0 || db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return (created, notified);
    }
}

/// <summary>Every hour (one round per instance at a time): creates the automatic lists, moves due dates and tells the responsible people. Logs counts and the type of an error only.</summary>
public sealed partial class ChecklistBackgroundService(IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<ChecklistBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "portal.checklists";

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
            var (created, notified) = await scope.ServiceProvider.GetRequiredService<ChecklistService>().RunAutomaticAsync(cancellationToken);
            if (created > 0 || notified > 0)
            {
                LogRound(created, notified);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Checklists: {Created} created, {Notified} due notices sent")]
    private partial void LogRound(int created, int notified);

    [LoggerMessage(Level = LogLevel.Error, Message = "Checklists failed ({ErrorType})")]
    private partial void LogFailed(string errorType);
}
