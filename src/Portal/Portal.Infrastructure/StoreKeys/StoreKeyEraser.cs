using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.StoreKeys;

/// <summary>The key stays (it belongs to the store) but nobody holds it any more; open handovers with the person are void; the person is no longer named in the steps.</summary>
public sealed class StoreKeyEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.StoreKeys.Where(k => k.HolderId == employeeId).ExecuteUpdateAsync(s => s.SetProperty(k => k.HolderId, (Guid?)null).SetProperty(k => k.HolderSince, (DateTimeOffset?)null), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.Status == Portal.Core.StoreKeys.StoreKeyTransferStatus.Pending && (t.FromId == employeeId || t.ToId == employeeId))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, Portal.Core.StoreKeys.StoreKeyTransferStatus.Cancelled), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.FromId == employeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.FromId, (Guid?)Guid.Empty), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.ToId == employeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.ToId, Guid.Empty), cancellationToken);
        await db.StoreKeyTransfers.Where(t => t.RequestedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.RequestedBy, Guid.Empty), cancellationToken);
    }
}
