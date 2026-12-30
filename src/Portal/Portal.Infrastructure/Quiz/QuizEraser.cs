using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Quiz;

/// <summary>Runs (with their questions and answers, by cascade) and obligations are class 2 and go with the person (decision 51).</summary>
public sealed class QuizEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.QuizRuns.Where(r => r.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.QuizAssignments.Where(a => a.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.QuizFailureShares.Where(s => s.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
