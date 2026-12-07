using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Core.LotteryStocks;
using Portal.Core.Logbook;
using Portal.Infrastructure;
using Portal.Infrastructure.Logbook;
using Portal.Infrastructure.LotteryStocks;
using Portal.Infrastructure.Messaging;
using Shared.Authorization;

namespace Portal.Api.LotteryStocks;

public sealed record LotteryStockStoreDto(Guid Id, string Number, string Name, bool CountedToday, DateOnly? LastDay);

/// <summary>The stores of the person with today's state. Never earlier values.</summary>
public sealed record LotteryStockFormDto(DateOnly Today, IReadOnlyList<LotteryStockStoreDto> Stores);

/// <summary><c>Values</c> by field key (<c>tickets.bayernlos</c>, <c>sales.bayernlos</c>, <c>cash.lottery</c>, <c>cash.zreport</c> ...), all required.</summary>
public sealed record SubmitLotteryStockRequest(Guid? StoreId, Dictionary<string, decimal?>? Values);

/// <summary>The answer to a submitted count (no earlier values). <c>Correction</c>: the store counted already today.</summary>
public sealed record LotteryStockSubmittedDto(Guid Id, DateOnly Day, DateTimeOffset CountedAt, bool Correction);

public sealed record LotteryStockDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, DateOnly Day, DateTimeOffset CountedAt, string? CountedBy, IReadOnlyDictionary<string, decimal> Values, bool Superseded);

public sealed record LotteryStockListDto(DateOnly Today, IReadOnlyList<LotteryStockStoreDto> Stores, IReadOnlyList<LotteryStockDto> Items);

/// <summary>
/// The Losbestand (decision 64): once a day the people of a store enter the tickets per game, the terminal sales and the lottery cash. Same rights as the change
/// money count: everybody for the own main store (<c>lotterystock:submit-own</c>), more stores with <c>lotterystock:submit</c>; reading (<c>lotterystock:read</c>
/// and always the stores of the districts a person leads) shows the history. Organisation data (class 1).
/// </summary>
public static class LotteryStockEndpoints
{
    private const int MaxItems = 500;

    public static WebApplication MapLotteryStockEndpoints(this WebApplication app)
    {
        app.MapGet("/api/lottery-stocks/form", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LotteryStockService service, CancellationToken ct) =>
            {
                var stores = await SubmitStoresAsync(user, access, db, ct);
                return Answer.Ok(new LotteryStockFormDto(service.Today(), await StoreStatesAsync(stores, service.Today(), db, ct)));
            })
            .RequireAuthorization();

        app.MapPost("/api/lottery-stocks", async (SubmitLotteryStockRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LotteryStockService service, CancellationToken ct) =>
            {
                var problems = new List<LotteryStockProblem>(LotteryStockRules.Validate(request.Values));
                if (request.StoreId is null)
                {
                    problems.Insert(0, new("storeId", Validator.Required));
                }

                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var allowed = await SubmitStoresAsync(user, access, db, ct, includeClosed: true);
                var store = allowed.FirstOrDefault(s => s.StoreId == request.StoreId!.Value)
                    ?? throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("create"));
                if (!store.IsActive)
                {
                    throw ApiException.Validation("storeId", "Diese Filiale ist geschlossen.");
                }

                var result = await service.SubmitAsync(store.StoreId, Me(user), request.Values!.ToDictionary(v => v.Key, v => v.Value!.Value, StringComparer.Ordinal), ct);
                return Answer.Created(new LotteryStockSubmittedDto(result.Count.Id, result.Count.Day, result.Count.CountedAt, result.Correction));
            })
            .RequireAuthorization();

        app.MapGet("/api/lottery-stocks", async (Guid? storeId, DateOnly? from, DateOnly? to, int? take, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, LotteryStockService service, CancellationToken ct) =>
            {
                var scope = await ReadReachAsync(user, access, structures, ct);
                if (storeId is { } one && !scope.Unrestricted && !scope.StoreIds.Contains(one))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var today = service.Today();
                var stores = await StoresInReachAsync(scope, db, ct, includeClosed: true);
                var byStore = stores.ToDictionary(s => s.StoreId);
                var since = from ?? today.AddDays(-30);
                var until = to ?? today;
                var query = db.LotteryStocks.AsNoTracking().Where(c => byStore.Keys.Contains(c.StoreId) && c.Day >= since && c.Day <= until);
                if (storeId is { } only)
                {
                    query = query.Where(c => c.StoreId == only);
                }

                var counts = await query.OrderByDescending(c => c.Day).ThenByDescending(c => c.CountedAt).Take(Math.Clamp(take ?? 200, 1, MaxItems)).ToListAsync(ct);
                var latest = counts.GroupBy(c => (c.StoreId, c.Day)).ToDictionary(g => g.Key, g => g.Max(c => c.CountedAt));
                var names = await db.People.AsNoTracking().Where(p => counts.Select(c => c.CountedBy).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                var open = stores.Where(s => s.IsActive).ToList();
                return Answer.Ok(new LotteryStockListDto(
                    today,
                    await StoreStatesAsync(open, today, db, ct),
                    [.. counts.Select(c => new LotteryStockDto(
                        c.Id, c.StoreId, byStore[c.StoreId].StoreNumber, byStore[c.StoreId].Name, c.Day, c.CountedAt, names.GetValueOrDefault(c.CountedBy),
                        LotteryStockService.Read(c), latest[(c.StoreId, c.Day)] != c.CountedAt))]));
            })
            .RequireAuthorization();

        return app;
    }

    private static async Task<List<StoreRecord>> SubmitStoresAsync(ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct, bool includeClosed = false)
    {
        var scoped = access.ReachOf(user, PortalPrivileges.LotteryStockSubmit);
        var own = access.ReachOf(user, PortalPrivileges.LotteryStockSubmitOwn);
        if (scoped is null && own is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("create"));
        }

        var stores = await StoresInReachAsync(scoped, db, ct, includeClosed);
        if (own is not null && await db.People.AsNoTracking().Where(p => p.EmployeeId == Me(user)).Select(p => p.HomeStoreId).FirstOrDefaultAsync(ct) is { } home && stores.All(s => s.StoreId != home))
        {
            var store = await db.Stores.AsNoTracking().FirstOrDefaultAsync(s => s.StoreId == home && (includeClosed || s.IsActive), ct);
            if (store is not null)
            {
                stores.Add(store);
                stores = [.. stores.OrderBy(s => s.StoreNumber, StringComparer.Ordinal)];
            }
        }

        return stores;
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static async Task<IReadOnlyList<LotteryStockStoreDto>> StoreStatesAsync(IReadOnlyList<StoreRecord> stores, DateOnly today, PortalDbContext db, CancellationToken ct)
    {
        var ids = stores.Select(s => s.StoreId).ToList();
        var last = await db.LotteryStocks.AsNoTracking().Where(c => ids.Contains(c.StoreId)).GroupBy(c => c.StoreId).Select(g => new { g.Key, Day = g.Max(c => c.Day) }).ToDictionaryAsync(g => g.Key, g => g.Day, ct);
        return [.. stores.Select(s => new LotteryStockStoreDto(s.StoreId, s.StoreNumber, s.Name, last.TryGetValue(s.StoreId, out var day) && day == today, last.TryGetValue(s.StoreId, out var d) ? d : null))];
    }

    private static async Task<List<StoreRecord>> StoresInReachAsync(PrivilegeReach? reach, PortalDbContext db, CancellationToken ct, bool includeClosed = false)
    {
        if (reach is null)
        {
            return [];
        }

        var query = db.Stores.AsNoTracking().Where(s => includeClosed || s.IsActive);
        if (!reach.Unrestricted)
        {
            var ids = reach.StoreIds.ToArray();
            query = query.Where(s => ids.Contains(s.StoreId));
        }

        return await query.OrderBy(s => s.StoreNumber).ToListAsync(ct);
    }

    private static async Task<PrivilegeReach> ReadReachAsync(ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, CancellationToken ct)
    {
        var own = access.ReachOf(user, PortalPrivileges.LotteryStockRead);
        if (own is { Unrestricted: true })
        {
            return own;
        }

        var district = CashRegisterReach.DistrictStores(await structures.LoadAsync(ct), Me(user));
        if (own is null && district.Count == 0)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
        }

        return PrivilegeReach.Stores((own?.StoreIds ?? new HashSet<Guid>()).Concat(district), own?.EmployeeIds ?? new HashSet<Guid>());
    }
}
