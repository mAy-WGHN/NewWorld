using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure.Messaging;

namespace Portal.Infrastructure.LotteryStocks;

/// <summary>The stocks stay (they belong to the store); the person who counted is no longer named.</summary>
public sealed class LotteryStockEraser(PortalDbContext db) : IPersonDataEraser
{
    public async Task EraseAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        await db.LotteryStocks.Where(c => c.CountedBy == employeeId).ExecuteUpdateAsync(s => s.SetProperty(c => c.CountedBy, Guid.Empty), cancellationToken);
    }
}
