using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Checklists;

/// <summary>The lists of the person (the points go with the list) and their membership of groups.</summary>
public sealed class ChecklistEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.Checklists.Where(c => c.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ChecklistGroupMembers.Where(m => m.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
