using Microsoft.EntityFrameworkCore;
using Portal.Infrastructure;

namespace Portal.Api.Http;

/// <summary>A store to assign to, with the number of people whose main store it is (without those who have left).</summary>
public sealed record AssignableStoreDto(Guid StoreId, string StoreNumber, string Name, int People);

/// <summary>Assigning a whole store (quiz and trainings): everybody whose main store it is, without the people who have left.</summary>
public static class StoreAssignment
{
    public static async Task<IReadOnlyList<AssignableStoreDto>> ListAsync(PortalDbContext db, DateOnly today, Func<Guid, bool> include, CancellationToken ct)
    {
        var stores = (await db.Stores.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.StoreNumber).ToListAsync(ct)).Where(s => include(s.StoreId)).ToList();
        var counts = await db.People.AsNoTracking()
            .Where(p => p.HomeStoreId != null && (p.ExitDate == null || p.ExitDate > today))
            .GroupBy(p => p.HomeStoreId!.Value)
            .Select(g => new { StoreId = g.Key, People = g.Count() })
            .ToDictionaryAsync(g => g.StoreId, g => g.People, ct);
        return [.. stores.Select(s => new AssignableStoreDto(s.StoreId, s.StoreNumber, s.Name, counts.GetValueOrDefault(s.StoreId)))];
    }

    /// <summary>The people of the stores. An unknown or closed store is refused.</summary>
    public static async Task<List<Guid>> MembersAsync(PortalDbContext db, IReadOnlyCollection<Guid> storeIds, DateOnly today, CancellationToken ct)
    {
        if (storeIds.Count == 0)
        {
            return [];
        }

        if (await db.Stores.CountAsync(s => storeIds.Contains(s.StoreId) && s.IsActive, ct) != storeIds.Count)
        {
            throw ApiException.Validation("storeIds", "Mindestens eine Filiale ist unbekannt oder geschlossen.");
        }

        return await db.People.AsNoTracking()
            .Where(p => p.HomeStoreId != null && storeIds.Contains(p.HomeStoreId.Value) && (p.ExitDate == null || p.ExitDate > today))
            .Select(p => p.EmployeeId)
            .ToListAsync(ct);
    }
}
