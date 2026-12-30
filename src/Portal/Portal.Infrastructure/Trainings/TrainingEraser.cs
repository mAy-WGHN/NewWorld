using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Trainings;

/// <summary>Assignments, runs (answers are class 2) and signatures go with the person; the trainings and their questions stay.</summary>
public sealed class TrainingEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.TrainingRuns.Where(r => r.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.TrainingSignatures.Where(s => s.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.TrainingAssignments.Where(a => a.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
