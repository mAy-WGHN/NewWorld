using BcIntegration.Contracts;
using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Reports;
using Shared.Authorization;
using Shared.Infrastructure.Messaging;
using Workforce.Contracts;

namespace Portal.Infrastructure.Messaging;

/// <summary>Read-only copy of a person (from BC Integration events). Organisation data only (class 1).</summary>
public sealed class PersonRecord
{
    public Guid EmployeeId { get; set; }
    public required string Name { get; set; }

    /// <summary>Personnel number (class 1), kept for the audit log.</summary>
    public string PersonnelNumber { get; set; } = string.Empty;

    /// <summary>The main store that counts: the one maintained in Access, otherwise <see cref="BcHomeStoreId"/>.</summary>
    public Guid? HomeStoreId { get; set; }

    /// <summary>BC's suggestion for the main store (not always maintained there).</summary>
    public Guid? BcHomeStoreId { get; set; }

    public DateOnly? EntryDate { get; set; }
    public DateOnly? ExitDate { get; set; }
}

/// <summary>
/// The main store of a person as Access publishes it (the one maintained there, otherwise BC's suggestion), from <c>PermissionsChanged</c>.
/// Kept separately so it survives arriving before the person's copy; older versions are ignored.
/// </summary>
public sealed class MainStoreCopyRecord
{
    public Guid EmployeeId { get; set; }
    public Guid? StoreId { get; set; }
    public long Version { get; set; }
}

/// <summary>Read-only copy of a store.</summary>
public sealed class StoreRecord
{
    public Guid StoreId { get; set; }
    public required string StoreNumber { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; }
}

public sealed class EmployeeChangedHandler(PortalDbContext db) : IMessageHandler<EmployeeChanged>
{
    public async Task HandleAsync(EmployeeChanged message, CancellationToken cancellationToken)
    {
        var person = await db.People.FindAsync([message.EmployeeId], cancellationToken);
        if (person is null)
        {
            person = new PersonRecord { EmployeeId = message.EmployeeId, Name = message.Name, PersonnelNumber = message.PersonnelNumber };
            db.People.Add(person);
        }

        person.Name = message.Name;
        person.PersonnelNumber = message.PersonnelNumber;
        // BC only suggests the main store; if Access has told us one, that one counts.
        person.BcHomeStoreId = message.HomeStoreId;
        person.HomeStoreId = (await db.MainStoreCopies.FindAsync([message.EmployeeId], cancellationToken))?.StoreId ?? message.HomeStoreId;
        person.EntryDate = message.EntryDate;
        person.ExitDate = message.ExitDate;
    }
}

/// <summary>Records the entry date of a known person; the full state (name, store) follows in <c>EmployeeChanged</c>, which creates the copy.</summary>
public sealed class EmployeeHiredHandler(PortalDbContext db) : IMessageHandler<EmployeeHired>
{
    public async Task HandleAsync(EmployeeHired message, CancellationToken cancellationToken)
    {
        if (await db.People.FindAsync([message.EmployeeId], cancellationToken) is { } person)
        {
            person.EntryDate = message.EntryDate;
        }
    }
}

/// <summary>Records the exit date of a known person (the Portal has no absences of its own to end).</summary>
public sealed class EmployeeLeftHandler(PortalDbContext db) : IMessageHandler<EmployeeLeft>
{
    public async Task HandleAsync(EmployeeLeft message, CancellationToken cancellationToken)
    {
        if (await db.People.FindAsync([message.EmployeeId], cancellationToken) is { } person)
        {
            person.ExitDate = message.ExitDate;
        }
    }
}

public sealed class StoreChangedHandler(PortalDbContext db) : IMessageHandler<StoreChanged>
{
    public async Task HandleAsync(StoreChanged message, CancellationToken cancellationToken)
    {
        var store = await db.Stores.FindAsync([message.StoreId], cancellationToken);
        if (store is null)
        {
            store = new StoreRecord { StoreId = message.StoreId, StoreNumber = message.StoreNumber, Name = message.Name };
            db.Stores.Add(store);
        }

        store.StoreNumber = message.StoreNumber;
        store.Name = message.Name;
        store.IsActive = message.IsActive;
    }
}

/// <summary>Deletes the copy of the person and their permission copy.</summary>
public sealed class EmployeeDataErasureRequestedHandler(PortalDbContext db, PermissionsChangedHandler permissions, Portal.Infrastructure.ItChecks.IItCheckImageStorage itImageStorage) : IMessageHandler<EmployeeDataErasureRequested>
{
    public async Task HandleAsync(EmployeeDataErasureRequested message, CancellationToken cancellationToken)
    {
        await db.People.Where(p => p.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.MainStoreCopies.Where(m => m.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ReportRecipients.Where(r => r.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.LogbookDistrictLeaders.Where(l => l.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.LogbookRegionLeaders.Where(l => l.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        // runs (with their questions and answers, by cascade) and obligations of the quiz are class 2 and go with the person (decision 51)
        await db.QuizRuns.Where(r => r.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.QuizAssignments.Where(a => a.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.QuizFailureShares.Where(s => s.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.Checklists.Where(c => c.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken); // the points go with the list
        await db.PersonRoles.Where(r => r.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        // requests of the office hours (note and callback number are class 2) go with the person; as a topic person or in time off they disappear, too
        await db.OfficeHourRequests.Where(r => r.RequesterId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.OfficeHourTopicPersons.Where(p => p.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.OfficeHourAway.Where(a => a.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        // which posts of the courier the person has seen goes with the person; the posts themselves stay
        await db.NewsReads.Where(r => r.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        // assignments and runs of the trainings (answers are class 2) go with the person; the trainings and their questions stay
        // the IT check: confirmations, screenshots (files too) and reminder marks of the person (class 2)
        var itImages = await db.ItCheckImages.Where(i => i.UploadedBy == message.EmployeeId).ToListAsync(cancellationToken);
        db.ItCheckImages.RemoveRange(itImages);
        await db.ItChecks.Where(c => c.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ItCheckReminders.Where(r => r.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        // the Filialcheck stays (it belongs to the store); the auditor and the people who uploaded photos are no longer named
        await db.StoreChecks.Where(c => c.AuditorId == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.AuditorId, Guid.Empty), cancellationToken);
        await db.StoreCheckPhotos.Where(c => c.UploadedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.UploadedBy, Guid.Empty), cancellationToken);
        await db.StoreCheckTemplates.Where(t => t.CreatedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.CreatedBy, Guid.Empty), cancellationToken);
        // the counts of the change money stay (they belong to the store); the person who counted is no longer named
        await db.ChangeCounts.Where(c => c.CountedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CountedBy, Guid.Empty), cancellationToken);
        await db.LotteryStocks.Where(c => c.CountedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CountedBy, Guid.Empty), cancellationToken);
        await db.MoneyCounts.Where(c => c.CountedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CountedBy, Guid.Empty), cancellationToken);
        // the expense statement belongs to the person: all their entries are deleted
        await db.ExpenseEntries.Where(e => e.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ExpenseCostCenters.Where(e => e.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        // the closing runs stay (they belong to the store); the person who started, ticked or completed is no longer named
        await db.ClosingRuns.Where(r => r.StartedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.StartedBy, Guid.Empty), cancellationToken);
        await db.ClosingRuns.Where(r => r.CompletedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.CompletedBy, Guid.Empty), cancellationToken);
        await db.ClosingRunSignatures.Where(s => s.SignedBy == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ClosingRunChecks.Where(c => c.CheckedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CheckedBy, Guid.Empty), cancellationToken);
        // digital keys: the key stays (it belongs to the store) but nobody holds it any more; open handovers with the person are void; the person is no longer named in the steps
        await db.StoreKeys.Where(k => k.HolderId == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(k => k.HolderId, (Guid?)null).SetProperty(k => k.HolderSince, (DateTimeOffset?)null), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.Status == Portal.Core.StoreKeys.StoreKeyTransferStatus.Pending && (t.FromId == message.EmployeeId || t.ToId == message.EmployeeId))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, Portal.Core.StoreKeys.StoreKeyTransferStatus.Cancelled), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.FromId == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.FromId, (Guid?)Guid.Empty), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.ToId == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.ToId, Guid.Empty), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.RequestedBy == message.EmployeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.RequestedBy, Guid.Empty), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var image in itImages)
        {
            itImageStorage.Delete(image.Id, image.Extension);
        }

        await db.TrainingRuns.Where(r => r.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.TrainingSignatures.Where(s => s.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.TrainingAssignments.Where(a => a.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ChecklistGroupMembers.Where(m => m.EmployeeId == message.EmployeeId).ExecuteDeleteAsync(cancellationToken);
        await permissions.EraseAsync(message.EmployeeId, cancellationToken);
    }
}

/// <summary>
/// Prepared (catalogue: Portal consumes the neutralised availability): the Portal API has no business function yet, so the message
/// is only acknowledged. TODO(Fachfunktion): store or forward when the Portal shows availability.
/// </summary>
public sealed class EmployeeAvailabilityChangedHandler : IMessageHandler<EmployeeAvailabilityChanged>
{
    public Task HandleAsync(EmployeeAvailabilityChanged message, CancellationToken cancellationToken) => Task.CompletedTask;
}
