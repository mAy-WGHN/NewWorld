using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Portal.Core;
using Portal.Core.ChangeCounts;
using Portal.Core.Logbook;
using Portal.Infrastructure.Logbook;
using Shared.Authorization;
using Shared.Infrastructure.Messaging;

namespace Portal.Infrastructure.ChangeCounts;

/// <summary>
/// One daily count of the change money of a store (decision 58). Counts are only added, never changed: a second count on the same day is a correction,
/// the last one of a day is the one that counts. <see cref="RollsJson"/> is a JSON object with the number of rolls by cent value (<c>{"200":3,...}</c>),
/// <see cref="DifferencesJson"/> the values that differed from the last count of an earlier day (empty if none, or if there was none before).
/// </summary>
public sealed class ChangeCountRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }

    /// <summary>The cash register counted (decision 66); <c>null</c> for a count made before registers were kept as master data (legacy, per store).</summary>
    public Guid? RegisterId { get; set; }

    /// <summary>The local day the count belongs to.</summary>
    public DateOnly Day { get; set; }

    public DateTimeOffset CountedAt { get; set; }
    public Guid CountedBy { get; set; }
    public required string RollsJson { get; set; }
    public decimal OtherAmount { get; set; }

    /// <summary>The count this one was compared with (the last of an earlier day), if any.</summary>
    public Guid? PreviousId { get; set; }

    public bool HasDifference { get; set; }
    public string? DifferencesJson { get; set; }
}

/// <summary>What was counted and what differed, as read from a record.</summary>
public sealed record ChangeCountView(IReadOnlyDictionary<string, int> Rolls, IReadOnlyList<ChangeCountDifference> Differences);

/// <summary>
/// The notifications of a difference, sent as <c>SendNotification</c> through the outbox in the same transaction as the count: to the district leaders of
/// the store (always, whatever their privileges) and to the holders of <c>changecount:receive-alerts</c> (revision and accounting). InApp and a generic
/// push; the text names the store (organisation data), never the values.
/// </summary>
public sealed class ChangeCountNotifier(Outbox<PortalDbContext> outbox, IPermissionCache permissions, TimeProvider time)
{
    public const string District = "portal.change-count-difference.district";
    public const string Audit = "portal.change-count-difference.audit";

    /// <summary>The holders of <c>changecount:receive-alerts</c> (revision and accounting).</summary>
    public IReadOnlyList<Guid> AuditRecipients() =>
        [.. permissions.All().Where(s => s.Privileges.ContainsKey(PortalPrivileges.ChangeCountReceiveAlerts)).Select(s => s.EmployeeId).Distinct().Order()];

    /// <summary>Tells the district leaders and the audit group once (a person in both gets one message). Returns how many messages went out.</summary>
    public int Difference(ChangeCountRecord count, string storeLabel, IEnumerable<Guid> districtLeaders, Guid actor)
    {
        var district = districtLeaders.Where(p => p != actor).Distinct().ToList();
        var audit = AuditRecipients().Where(p => p != actor && !district.Contains(p)).ToList();
        return (Send(District, count, storeLabel, district) ? 1 : 0) + (Send(Audit, count, storeLabel, audit) ? 1 : 0);
    }

    private bool Send(string template, ChangeCountRecord count, string storeLabel, List<Guid> recipients)
    {
        if (recipients.Count == 0)
        {
            return false;
        }

        var now = time.GetUtcNow();
        outbox.Send(new SendNotification(
            Guid.CreateVersion7(now), count.Id, now, new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{template}:{count.Id}"))[..16]), recipients, template,
            new Dictionary<string, string> { ["store"] = storeLabel }, [NotificationChannel.InApp, NotificationChannel.Push], "/change-counts"));
        return true;
    }
}

/// <summary>
/// Submitting a count and reading it back (decision 58): the day is the local day, the comparison is with the last count of an <b>earlier</b> day, a
/// difference in any value tells the district leaders and the audit group. Counts older than <see cref="ChangeCountRules.RetentionDays"/> are deleted
/// when a new one comes in.
/// </summary>
public sealed class ChangeCountService(PortalDbContext db, LogbookStructureStore structures, ChangeCountNotifier notifier, LogbookOptions options, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);

    public sealed record Submitted(ChangeCountRecord Count, bool Correction, int Notified);

    /// <summary>Counts one cash register of the store (decision 66); the comparison and the correction are per register. <paramref name="storeLabel"/> names store and register for the alert.</summary>
    public async Task<Submitted> SubmitAsync(Guid storeId, Guid registerId, string storeLabel, Guid by, IReadOnlyDictionary<string, int> rolls, decimal other, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var day = ChangeCountRules.DayOf(now, options.Zone);

        var previous = await db.ChangeCounts.AsNoTracking().Where(c => c.StoreId == storeId && c.RegisterId == registerId && c.Day < day)
            .OrderByDescending(c => c.Day).ThenByDescending(c => c.CountedAt).FirstOrDefaultAsync(cancellationToken);
        var differences = previous is null
            ? []
            : ChangeCountRules.Differences(Read(previous).Rolls, previous.OtherAmount, rolls, other);

        var count = new ChangeCountRecord
        {
            StoreId = storeId, RegisterId = registerId, Day = day, CountedAt = now, CountedBy = by, RollsJson = JsonSerializer.Serialize(rolls, Json), OtherAmount = other,
            PreviousId = previous?.Id, HasDifference = differences.Count > 0, DifferencesJson = differences.Count > 0 ? JsonSerializer.Serialize(differences, Json) : null,
        };
        var correction = await db.ChangeCounts.AnyAsync(c => c.StoreId == storeId && c.RegisterId == registerId && c.Day == day, cancellationToken);
        db.ChangeCounts.Add(count);

        var notified = 0;
        if (differences.Count > 0)
        {
            var structure = await structures.LoadAsync(cancellationToken);
            var leaders = structure.Stores.Where(s => s.StoreId == storeId).SelectMany(s => structure.Districts.Where(d => d.Id == s.DistrictId).SelectMany(d => d.LeaderIds));
            notified = notifier.Difference(count, storeLabel, leaders, by);
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.ChangeCounts.Where(c => c.Day < day.AddDays(-ChangeCountRules.RetentionDays)).ExecuteDeleteAsync(cancellationToken);
        return new Submitted(count, correction, notified);
    }

    public static ChangeCountView Read(ChangeCountRecord count) => new(
        JsonSerializer.Deserialize<Dictionary<string, int>>(count.RollsJson, Json) ?? [],
        count.DifferencesJson is null ? [] : JsonSerializer.Deserialize<List<ChangeCountDifference>>(count.DifferencesJson, Json) ?? []);
}
