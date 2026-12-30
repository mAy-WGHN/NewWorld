using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.CashRegisters;

/// <summary>The registers, their history and the seal photos stay (they belong to the store); the person is no longer named.</summary>
public sealed class CashRegisterEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.CashRegisters.Where(r => r.LastRecordedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.LastRecordedBy, Guid.Empty), cancellationToken);
        await db.CashRegisters.Where(r => r.StateChangedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.StateChangedBy, Guid.Empty), cancellationToken);
        await db.CashRegisters.Where(r => r.SealAttachedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.SealAttachedBy, (Guid?)null), cancellationToken);
        await db.CashRegisterEvents.Where(e => e.By == employeeId).ExecuteUpdateAsync(s => s.SetProperty(e => e.By, Guid.Empty), cancellationToken);
        await db.CashRegisterEvents.Where(e => e.AttachedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(e => e.AttachedBy, (Guid?)null), cancellationToken);
        await db.CashRegisterPhotos.Where(p => p.UploadedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(p => p.UploadedBy, Guid.Empty), cancellationToken);
        await db.CashRegisterReminderSettings.Where(r => r.ChangedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ChangedBy, (Guid?)null), cancellationToken);
    }
}
