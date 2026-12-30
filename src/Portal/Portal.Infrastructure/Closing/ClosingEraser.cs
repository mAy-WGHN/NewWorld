using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Closing;

/// <summary>The closing runs stay (they belong to the store); the person who started, ticked, signed or completed is no longer named.</summary>
public sealed class ClosingEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.ClosingRuns.Where(r => r.StartedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.StartedBy, Guid.Empty), cancellationToken);
        await db.ClosingRuns.Where(r => r.CompletedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.CompletedBy, Guid.Empty), cancellationToken);
        await db.ClosingRunSignatures.Where(s => s.SignedBy == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.ClosingRunChecks.Where(c => c.CheckedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CheckedBy, Guid.Empty), cancellationToken);
    }
}
