using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.StoreRegisters;
using Shared.Authorization;

namespace Portal.Api.StoreRegisters;

public sealed record StoreCodeDto(string Code, string StoreNumber, string StoreName);

/// <summary>An empty <c>Code</c> removes the code of the store.</summary>
public sealed record StoreCodeItem(Guid? StoreId, string? Code);

public sealed record StoreCodesRequest(IReadOnlyList<StoreCodeItem>? Items);

/// <summary>
/// The short codes of the stores (BC work locations like "HO"), so that screens can show the store instead of the code. Organisation data
/// (class 1): every signed-in person may read them, <c>storeregister:manage</c> changes them for the stores in reach, all or nothing.
/// </summary>
public static class StoreCodeEndpoints
{
    public static WebApplication MapStoreCodeEndpoints(this WebApplication app)
    {
        // closed stores stay in: old stamps still name them
        app.MapGet("/api/store-codes", async (PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(await db.StoreCodes.AsNoTracking()
                    .Join(db.Stores, c => c.StoreId, s => s.StoreId, (c, s) => new { c.Code, s.StoreNumber, s.Name })
                    .OrderBy(x => x.Code)
                    .Select(x => new StoreCodeDto(x.Code, x.StoreNumber, x.Name))
                    .ToListAsync(ct)))
            .RequireAuthorization();

        app.MapPut("/api/store-codes", async (StoreCodesRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var items = request.Items ?? [];
                if (items.Count == 0 || items.Any(i => i?.StoreId is null) || items.DistinctBy(i => i.StoreId).Count() != items.Count)
                {
                    throw ApiException.Validation("items", "Bitte jede Filiale genau einmal angeben.");
                }

                var wanted = items.ToDictionary(i => i.StoreId!.Value, i => (i.Code ?? string.Empty).Trim().ToUpperInvariant());
                if (wanted.Values.Any(c => c.Length > StoreCodeRecord.MaxLength || c.Any(char.IsControl)))
                {
                    throw ApiException.Validation("items", $"Ein Kürzel darf höchstens {StoreCodeRecord.MaxLength} Zeichen lang sein.");
                }

                var reach = access.ReachOf(user, PortalPrivileges.StoreRegisterManage);
                foreach (var storeId in wanted.Keys)
                {
                    await StoreRegisterEndpoints.EnsureStoreAsync(storeId, reach, db, ct);
                }

                var ids = wanted.Keys.ToList();
                var others = await db.StoreCodes.AsNoTracking().Where(c => !ids.Contains(c.StoreId)).Select(c => c.Code).ToListAsync(ct);
                var taken = wanted.Values.Where(c => c.Length > 0).Concat(others).GroupBy(c => c, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
                if (taken is not null)
                {
                    throw Taken(taken.Key);
                }

                var rows = await db.StoreCodes.Where(c => ids.Contains(c.StoreId)).ToListAsync(ct);
                var changed = rows.Where(r => wanted[r.StoreId] != r.Code).ToList();
                var added = wanted.Where(w => w.Value.Length > 0 && rows.All(r => r.StoreId != w.Key || r.Code != w.Value));
                try
                {
                    // two steps, so that two stores can swap their codes despite the unique index
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    db.StoreCodes.RemoveRange(changed);
                    await db.SaveChangesAsync(ct);
                    db.StoreCodes.AddRange(added.Select(w => new StoreCodeRecord { StoreId = w.Key, Code = w.Value }));
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                catch (DbUpdateException)
                {
                    throw Taken(null); // somebody else was faster
                }

                return Results.NoContent();
            })
            .RequireAuthorization(AppPolicies.Privilege(PortalPrivileges.StoreRegisterManage));

        return app;
    }

    private static ApiException Taken(string? code) =>
        ApiException.Conflict(code is null ? "Eines der Kürzel ist schon vergeben." : $"Das Kürzel „{code}“ ist schon vergeben.");
}
