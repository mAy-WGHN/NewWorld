using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Expenses;

/// <summary>The expense statement belongs to the person: all their entries are deleted.</summary>
public sealed class ExpenseEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.ExpenseEntries.Where(e => e.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ExpenseCostCenters.Where(e => e.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
