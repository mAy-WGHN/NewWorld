using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.StoreChecks;

/// <summary>The Filialcheck stays (it belongs to the store); the auditor and the people who uploaded photos are no longer named.</summary>
public sealed class StoreCheckEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.StoreChecks.Where(c => c.AuditorId == employeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.AuditorId, Guid.Empty), cancellationToken);
        await db.StoreCheckPhotos.Where(c => c.UploadedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.UploadedBy, Guid.Empty), cancellationToken);
        await db.StoreCheckTemplates.Where(t => t.CreatedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(t => t.CreatedBy, Guid.Empty), cancellationToken);
    }
}
