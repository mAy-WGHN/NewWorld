using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portal.Core.ChangeCounts;
using Portal.Core.Logbook;
using Portal.Core.LotteryStocks;
using Portal.Infrastructure.Logbook;

namespace Portal.Infrastructure.LotteryStocks;

/// <summary>
/// One daily lottery stock count of a store (decision 64). Counts are only added, never changed: a second count on the same day is a correction, the last one of a
/// day is the one that counts. <see cref="ValuesJson"/> is a JSON object by field key (<see cref="LotteryStockRules.Keys"/>).
/// </summary>
public sealed class LotteryStockRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }

    /// <summary>The local day the count belongs to.</summary>
    public DateOnly Day { get; set; }

    public DateTimeOffset CountedAt { get; set; }
    public Guid CountedBy { get; set; }
    public required string ValuesJson { get; set; }
}

/// <summary>Submitting a lottery stock count and reading it back; counts older than <see cref="LotteryStockRules.RetentionDays"/> are deleted when a new one comes in.</summary>
public sealed class LotteryStockService(PortalDbContext db, LogbookOptions options, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);

    public sealed record Submitted(LotteryStockRecord Count, bool Correction);

    public DateOnly Today() => ChangeCountRules.DayOf(time.GetUtcNow(), options.Zone);

    public async Task<Submitted> SubmitAsync(Guid storeId, Guid by, IReadOnlyDictionary<string, decimal> values, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var day = Today();
        var count = new LotteryStockRecord { StoreId = storeId, Day = day, CountedAt = now, CountedBy = by, ValuesJson = JsonSerializer.Serialize(values, Json) };
        var correction = await db.LotteryStocks.AnyAsync(c => c.StoreId == storeId && c.Day == day, cancellationToken);
        db.LotteryStocks.Add(count);
        await db.SaveChangesAsync(cancellationToken);
        await db.LotteryStocks.Where(c => c.Day < day.AddDays(-LotteryStockRules.RetentionDays)).ExecuteDeleteAsync(cancellationToken);
        return new Submitted(count, correction);
    }

    public static IReadOnlyDictionary<string, decimal> Read(LotteryStockRecord count) =>
        JsonSerializer.Deserialize<Dictionary<string, decimal>>(count.ValuesJson, Json) ?? [];
}
