using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.ItChecks;

/// <summary>The IT check: confirmations, screenshots (files too) and reminder marks of the person (class 2).</summary>
public sealed class ItCheckEraser(PortalDbContext db, IItCheckImageStorage storage) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var images = await db.ItCheckImages.Where(i => i.UploadedBy == employeeId).ToListAsync(cancellationToken);
        db.ItCheckImages.RemoveRange(images);
        await db.ItChecks.Where(c => c.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ItCheckReminders.Where(r => r.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var image in images)
        {
            storage.Delete(image.Id, image.Extension);
        }
    }
}
