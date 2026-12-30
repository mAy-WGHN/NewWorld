using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.News;

/// <summary>Which posts of the courier the person has seen goes with the person; the posts themselves stay.</summary>
public sealed class NewsEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.NewsReads.Where(r => r.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
