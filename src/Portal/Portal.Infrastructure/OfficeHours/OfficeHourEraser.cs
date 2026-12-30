using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.OfficeHours;

/// <summary>Requests (note and callback number are class 2) go with the person; as a topic person or in time off they disappear, too.</summary>
public sealed class OfficeHourEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.OfficeHourRequests.Where(r => r.RequesterId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.OfficeHourTopicPersons.Where(p => p.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
        await db.OfficeHourAway.Where(a => a.EmployeeId == employeeId).ExecuteDeleteAsync(cancellationToken);
    }
}
