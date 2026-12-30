using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.ChangeCounts;

/// <summary>The counts stay (they belong to the store); the person who counted is no longer named.</summary>
public sealed class ChangeCountEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.ChangeCounts.Where(c => c.CountedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CountedBy, Guid.Empty), cancellationToken);
    }
}
