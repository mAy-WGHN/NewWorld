using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portal.Core.ChangeCounts;
using Portal.Core.Logbook;
using Portal.Core.MoneyCounts;
using Portal.Infrastructure.Logbook;

namespace Portal.Infrastructure.MoneyCounts;

/// <summary>
/// One daily money count (banknotes) count of a store (decision 65). Counts are only added, never changed: a second count on the same day is a correction, the last one of a
/// day is the one that counts. <see cref="ValuesJson"/> is a JSON object by field key (<see cref="MoneyCountRules.Keys"/>).
/// </summary>
public sealed class MoneyCountRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }

    /// <summary>The cash register counted (decision 66); <c>null</c> for a count made before registers were kept as master data (legacy, per store).</summary>
    public Guid? RegisterId { get; set; }

    /// <summary>The local day the count belongs to.</summary>
    public DateOnly Day { get; set; }

    public DateTimeOffset CountedAt { get; set; }
    public Guid CountedBy { get; set; }
    public required string ValuesJson { get; set; }
}

/// <summary>Submitting a money count count and reading it back; counts older than <see cref="MoneyCountRules.RetentionDays"/> are deleted when a new one comes in.</summary>
public sealed class MoneyCountService(PortalDbContext db, LogbookOptions options, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);

    public sealed record Submitted(MoneyCountRecord Count, bool Correction);

    public DateOnly Today() => ChangeCountRules.DayOf(time.GetUtcNow(), options.Zone);

    /// <summary>Counts one cash register of the store (decision 66); a second count of the same register on the same day is the correction.</summary>
    public async Task<Submitted> SubmitAsync(Guid storeId, Guid registerId, Guid by, IReadOnlyDictionary<string, decimal> values, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var day = Today();
        var count = new MoneyCountRecord { StoreId = storeId, RegisterId = registerId, Day = day, CountedAt = now, CountedBy = by, ValuesJson = JsonSerializer.Serialize(values, Json) };
        var correction = await db.MoneyCounts.AnyAsync(c => c.StoreId == storeId && c.RegisterId == registerId && c.Day == day, cancellationToken);
        db.MoneyCounts.Add(count);
        await db.SaveChangesAsync(cancellationToken);
        await db.MoneyCounts.Where(c => c.Day < day.AddDays(-MoneyCountRules.RetentionDays)).ExecuteDeleteAsync(cancellationToken);
        return new Submitted(count, correction);
    }

    public static IReadOnlyDictionary<string, decimal> Read(MoneyCountRecord count) =>
        JsonSerializer.Deserialize<Dictionary<string, decimal>>(count.ValuesJson, Json) ?? [];
}
