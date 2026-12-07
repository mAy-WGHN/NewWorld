using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Core.CashRegisters;
using Portal.Infrastructure;
using Portal.Infrastructure.CashRegisters;

namespace Portal.Api.CashRegisters;

/// <summary>
/// The cash registers a store can be counted for (decision 66): the active entries of the kind <see cref="CashRegisterKind.Register"/> (the key box has no
/// change money and no money count). Shared by the pages "Wechselgeld zählen" and "Geldzählung" and by the closing wizard.
/// </summary>
public static class CountableRegisters
{
    /// <summary>The countable registers of the stores, by store, ordered by name.</summary>
    public static async Task<Dictionary<Guid, List<CashRegisterRecord>>> OfStoresAsync(PortalDbContext db, IReadOnlyCollection<Guid> storeIds, CancellationToken cancellationToken)
    {
        var rows = await db.CashRegisters.AsNoTracking()
            .Where(r => storeIds.Contains(r.StoreId) && r.IsActive && r.Kind == CashRegisterKind.Register).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.StoreId).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    /// <summary>
    /// The register to count: it has to be named (422), belong to the store and be an active cash register (422 otherwise; a store without registers cannot
    /// be counted for until the Head Office has entered them).
    /// </summary>
    public static async Task<CashRegisterRecord> EnsureAsync(PortalDbContext db, Guid storeId, Guid? registerId, CancellationToken cancellationToken)
    {
        if (registerId is null)
        {
            throw ApiException.Validation("registerId", "Bitte die Kasse wählen.");
        }

        var row = await db.CashRegisters.AsNoTracking().FirstOrDefaultAsync(r => r.Id == registerId.Value && r.StoreId == storeId && r.IsActive && r.Kind == CashRegisterKind.Register, cancellationToken);
        return row ?? throw ApiException.Validation("registerId", "Diese Kasse gibt es in dieser Filiale nicht (mehr). Die Kassen einer Filiale pflegt die Verwaltung unter „Filialen“.");
    }

    public static string Label(Portal.Infrastructure.Messaging.StoreRecord store, CashRegisterRecord register) => $"{store.StoreNumber} {store.Name} – {register.Name}";
}
