using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.CashRegisters;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Core.MoneyCounts;
using Portal.Core.Logbook;
using Portal.Infrastructure;
using Portal.Infrastructure.Logbook;
using Portal.Infrastructure.MoneyCounts;
using Portal.Infrastructure.Messaging;
using Shared.Authorization;

namespace Portal.Api.MoneyCounts;

/// <summary>A cash register of the store to count for (decision 66) with today's state.</summary>
public sealed record MoneyCountRegisterDto(Guid Id, string Name, bool CountedToday, DateOnly? LastDay);

/// <summary>A store with its cash registers; <c>CountedToday</c> is true when the store has registers and every one was counted today.</summary>
public sealed record MoneyCountStoreDto(Guid Id, string Number, string Name, bool CountedToday, DateOnly? LastDay, IReadOnlyList<MoneyCountRegisterDto> Registers);

/// <summary>The stores of the person with today's state. Never earlier values.</summary>
public sealed record MoneyCountFormDto(DateOnly Today, IReadOnlyList<MoneyCountStoreDto> Stores);

/// <summary><c>Values</c> by field key (<c>notes.5</c>, <c>notes.10</c> ... <c>notes.500</c>: number of notes), all required.</summary>
public sealed record SubmitMoneyCountRequest(Guid? StoreId, Guid? RegisterId, Dictionary<string, decimal?>? Values);

/// <summary>The answer to a submitted count (no earlier values). <c>Correction</c>: the store counted already today.</summary>
public sealed record MoneyCountSubmittedDto(Guid Id, DateOnly Day, DateTimeOffset CountedAt, bool Correction);

public sealed record MoneyCountDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, Guid? RegisterId, string? RegisterName, DateOnly Day, DateTimeOffset CountedAt, string? CountedBy, IReadOnlyDictionary<string, decimal> Values, decimal Total, bool Superseded);

public sealed record MoneyCountListDto(DateOnly Today, IReadOnlyList<MoneyCountStoreDto> Stores, IReadOnlyList<MoneyCountDto> Items);

/// <summary>
/// The Geldzählung (decision 65): once a day the people of a store enter the number of euro banknotes per value. Same rights as the change
/// money count: everybody for the own main store (<c>moneycount:submit-own</c>), more stores with <c>moneycount:submit</c>; reading (<c>moneycount:read</c>
/// and always the stores of the districts a person leads) shows the history. Organisation data (class 1).
/// </summary>
public static class MoneyCountEndpoints
{
    private const int MaxItems = 500;

    public static WebApplication MapMoneyCountEndpoints(this WebApplication app)
    {
        app.MapGet("/api/money-counts/form", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, MoneyCountService service, CancellationToken ct) =>
            {
                var stores = await SubmitStoresAsync(user, access, db, ct);
                return Answer.Ok(new MoneyCountFormDto(service.Today(), await StoreStatesAsync(stores, service.Today(), db, ct)));
            })
            .RequireAuthorization();

        app.MapPost("/api/money-counts", async (SubmitMoneyCountRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, MoneyCountService service, CancellationToken ct) =>
            {
                var problems = new List<MoneyCountProblem>(MoneyCountRules.Validate(request.Values));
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

                var register = await CountableRegisters.EnsureAsync(db, store.StoreId, request.RegisterId, ct);
                var result = await service.SubmitAsync(store.StoreId, register.Id, Me(user), request.Values!.ToDictionary(v => v.Key, v => v.Value!.Value, StringComparer.Ordinal), ct);
                return Answer.Created(new MoneyCountSubmittedDto(result.Count.Id, result.Count.Day, result.Count.CountedAt, result.Correction));
            })
            .RequireAuthorization();

        app.MapGet("/api/money-counts", async (Guid? storeId, DateOnly? from, DateOnly? to, int? take, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, MoneyCountService service, CancellationToken ct) =>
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
                var query = db.MoneyCounts.AsNoTracking().Where(c => byStore.Keys.Contains(c.StoreId) && c.Day >= since && c.Day <= until);
                if (storeId is { } only)
                {
                    query = query.Where(c => c.StoreId == only);
                }

                var counts = await query.OrderByDescending(c => c.Day).ThenByDescending(c => c.CountedAt).Take(Math.Clamp(take ?? 200, 1, MaxItems)).ToListAsync(ct);
                var latest = counts.GroupBy(c => (c.StoreId, c.RegisterId, c.Day)).ToDictionary(g => g.Key, g => g.Max(c => c.CountedAt));
                var names = await db.People.AsNoTracking().Where(p => counts.Select(c => c.CountedBy).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                var registerNames = await db.CashRegisters.AsNoTracking().Where(r => byStore.Keys.Contains(r.StoreId)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
                var open = stores.Where(s => s.IsActive).ToList();
                return Answer.Ok(new MoneyCountListDto(
                    today,
                    await StoreStatesAsync(open, today, db, ct),
                    [.. counts.Select(c => new MoneyCountDto(
                        c.Id, c.StoreId, byStore[c.StoreId].StoreNumber, byStore[c.StoreId].Name, c.RegisterId, c.RegisterId is { } rid ? registerNames.GetValueOrDefault(rid) : null, c.Day, c.CountedAt, names.GetValueOrDefault(c.CountedBy),
                        MoneyCountService.Read(c), MoneyCountRules.Total(MoneyCountService.Read(c)), latest[(c.StoreId, c.RegisterId, c.Day)] != c.CountedAt))]));
            })
            .RequireAuthorization();

        return app;
    }

    private static async Task<List<StoreRecord>> SubmitStoresAsync(ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct, bool includeClosed = false)
    {
        var scoped = access.ReachOf(user, PortalPrivileges.MoneyCountSubmit);
        var own = access.ReachOf(user, PortalPrivileges.MoneyCountSubmitOwn);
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

    private static async Task<IReadOnlyList<MoneyCountStoreDto>> StoreStatesAsync(IReadOnlyList<StoreRecord> stores, DateOnly today, PortalDbContext db, CancellationToken ct)
    {
        var ids = stores.Select(s => s.StoreId).ToList();
        var registers = await CountableRegisters.OfStoresAsync(db, ids, ct);
        var registerIds = registers.Values.SelectMany(r => r).Select(r => r.Id).ToList();
        var last = await db.MoneyCounts.AsNoTracking().Where(c => c.RegisterId != null && registerIds.Contains(c.RegisterId.Value)).GroupBy(c => c.RegisterId!.Value)
            .Select(g => new { g.Key, Day = g.Max(c => c.Day) }).ToDictionaryAsync(g => g.Key, g => g.Day, ct);
        return [.. stores.Select(s =>
        {
            var own = (registers.GetValueOrDefault(s.StoreId) ?? []).Select(r => new MoneyCountRegisterDto(r.Id, r.Name, last.TryGetValue(r.Id, out var day) && day == today, last.TryGetValue(r.Id, out var d) ? d : null)).ToList();
            return new MoneyCountStoreDto(s.StoreId, s.StoreNumber, s.Name, own.Count > 0 && own.All(r => r.CountedToday), own.Count == 0 ? null : own.Max(r => r.LastDay), own);
        })];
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
        var own = access.ReachOf(user, PortalPrivileges.MoneyCountRead);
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
