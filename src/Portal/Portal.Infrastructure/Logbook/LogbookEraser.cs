using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Logbook;

/// <summary>No longer leads a district or a region.</summary>
public sealed class LogbookEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.LogbookDistrictLeaders.Where(l => l.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.LogbookRegionLeaders.Where(l => l.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
