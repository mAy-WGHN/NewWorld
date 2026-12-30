using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.Reports;

/// <summary>No longer a recipient of new reports.</summary>
public sealed class ReportRecipientEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.ReportRecipients.Where(r => r.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
