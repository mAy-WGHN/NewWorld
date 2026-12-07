using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.CashRegisters;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Core.ChangeCounts;
using Portal.Core.Logbook;
using Portal.Infrastructure;
using Portal.Infrastructure.ChangeCounts;
using Portal.Infrastructure.Logbook;
using Shared.Authorization;

namespace Portal.Api.ChangeCounts;

/// <summary>A cash register of the store to count for (decision 66) with today's state.</summary>
public sealed record ChangeCountRegisterDto(Guid Id, string Name, bool CountedToday, DateOnly? LastDay);

/// <summary>A store with its cash registers; <c>CountedToday</c> is true when the store has registers and every one was counted today.</summary>
public sealed record ChangeCountStoreDto(Guid Id, string Number, string Name, bool CountedToday, DateOnly? LastDay, IReadOnlyList<ChangeCountRegisterDto> Registers);

/// <summary>What the people of a store see: their stores and whether today's count is in. Never the values.</summary>
public sealed record ChangeCountFormDto(DateOnly Today, IReadOnlyList<ChangeCountStoreDto> Stores);

/// <summary><c>Rolls</c> by cent value (<c>"200"</c>, <c>"100"</c>, <c>"50"</c> ... <c>"1"</c>), all required; <c>OtherAmount</c> in EUR.</summary>
public sealed record SubmitChangeCountRequest(Guid? StoreId, Guid? RegisterId, Dictionary<string, int?>? Rolls, decimal? OtherAmount);

/// <summary>The answer to a submitted count: no values, no hint whether it differs (the person counts blind). <c>Correction</c>: the store counted already today.</summary>
public sealed record ChangeCountSubmittedDto(Guid Id, DateOnly Day, DateTimeOffset CountedAt, bool Correction);

public sealed record ChangeCountDifferenceDto(string Key, string Label, decimal Previous, decimal Current);

public sealed record ChangeCountDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, Guid? RegisterId, string? RegisterName, DateOnly Day, DateTimeOffset CountedAt, string? CountedBy,
    IReadOnlyDictionary<string, int> Rolls, decimal OtherAmount, bool HasDifference, IReadOnlyList<ChangeCountDifferenceDto> Differences, bool Superseded);

public sealed record ChangeCountListDto(DateOnly Today, IReadOnlyList<ChangeCountStoreDto> Stores, IReadOnlyList<ChangeCountDto> Items);

/// <summary>
/// The Wechselgeld-Bestandsabfrage (decision 58): once a day the people of a store count the rolls per coin value and the other cash. Submitting
/// (<c>changecount:submit</c>) shows no earlier values, so nobody copies the count of the day before; reading (<c>changecount:read</c>, plus <b>always</b>
/// the stores of the districts a person leads) shows the history with the differences to the last count of an earlier day. A difference in any value
/// tells the district leaders and the holders of <c>changecount:receive-alerts</c> (revision and accounting). Organisation data (class 1).
/// </summary>
public static class ChangeCountEndpoints
{
    private const int MaxItems = 500;

    public static WebApplication MapChangeCountEndpoints(this WebApplication app)
    {
        // The stores a person may count for, with today's state.
        app.MapGet("/api/change-counts/form", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var today = ChangeCountRules.DayOf(clock.GetUtcNow(), options.Zone);
                var stores = await SubmitStoresAsync(user, access, db, ct);
                return Answer.Ok(new ChangeCountFormDto(today, await StoreStatesAsync(stores, today, db, ct)));
            })
            .RequireAuthorization();

        app.MapPost("/api/change-counts", async (SubmitChangeCountRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, ChangeCountService service, CancellationToken ct) =>
            {
                var problems = new List<ChangeCountProblem>(ChangeCountRules.Validate(request.Rolls, request.OtherAmount));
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
                var rolls = request.Rolls!.ToDictionary(r => r.Key, r => r.Value!.Value, StringComparer.Ordinal);
                var result = await service.SubmitAsync(store.StoreId, register.Id, CountableRegisters.Label(store, register), Me(user), rolls, request.OtherAmount!.Value, ct);
                return Answer.Created(new ChangeCountSubmittedDto(result.Count.Id, result.Count.Day, result.Count.CountedAt, result.Correction));
            })
            .RequireAuthorization();

        // The history: the counts of the stores in reach, newest first, with the differences to the last count of an earlier day.
        app.MapGet("/api/change-counts", async (Guid? storeId, DateOnly? from, DateOnly? to, int? take, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var scope = await ReadReachAsync(user, access, structures, ct);
                if (storeId is { } one && !scope.Unrestricted && !scope.StoreIds.Contains(one))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var today = ChangeCountRules.DayOf(clock.GetUtcNow(), options.Zone);
                var stores = await StoresInReachAsync(scope, db, ct, includeClosed: true);
                var byStore = stores.ToDictionary(s => s.StoreId);
                var since = from ?? today.AddDays(-30);
                var until = to ?? today;
                var query = db.ChangeCounts.AsNoTracking().Where(c => byStore.Keys.Contains(c.StoreId) && c.Day >= since && c.Day <= until);
                if (storeId is { } only)
                {
                    query = query.Where(c => c.StoreId == only);
                }

                var counts = await query.OrderByDescending(c => c.Day).ThenByDescending(c => c.CountedAt).Take(Math.Clamp(take ?? 200, 1, MaxItems)).ToListAsync(ct);
                var latest = counts.GroupBy(c => (c.StoreId, c.RegisterId, c.Day)).ToDictionary(g => g.Key, g => g.Max(c => c.CountedAt));
                var names = await db.People.AsNoTracking().Where(p => counts.Select(c => c.CountedBy).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                var registerNames = await db.CashRegisters.AsNoTracking().Where(r => byStore.Keys.Contains(r.StoreId)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);

                var open = stores.Where(s => s.IsActive).ToList();
                return Answer.Ok(new ChangeCountListDto(
                    today,
                    await StoreStatesAsync(open, today, db, ct),
                    [.. counts.Select(c => ToDto(c, byStore[c.StoreId], c.RegisterId is { } rid ? registerNames.GetValueOrDefault(rid) : null, names, latest[(c.StoreId, c.RegisterId, c.Day)] != c.CountedAt))]));
            })
            .RequireAuthorization();

        return app;
    }

    private static ChangeCountDto ToDto(ChangeCountRecord c, Portal.Infrastructure.Messaging.StoreRecord store, string? registerName, IReadOnlyDictionary<Guid, string> names, bool superseded)
    {
        var view = ChangeCountService.Read(c);
        return new ChangeCountDto(
            c.Id, c.StoreId, store.StoreNumber, store.Name, c.RegisterId, registerName, c.Day, c.CountedAt, names.GetValueOrDefault(c.CountedBy), view.Rolls, c.OtherAmount, c.HasDifference,
            [.. view.Differences.Select(d => new ChangeCountDifferenceDto(d.Key, ChangeCountRules.Label(d.Key), d.Previous, d.Current))], superseded);
    }

    /// <summary>
    /// The stores a person may count for: the stores of <c>changecount:submit</c> and, with <c>changecount:submit-own</c> (every employee), the own main store.
    /// Neither privilege: 403. Without a main store the second kind gives nothing.
    /// </summary>
    private static async Task<List<Portal.Infrastructure.Messaging.StoreRecord>> SubmitStoresAsync(ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct, bool includeClosed = false)
    {
        var scoped = access.ReachOf(user, PortalPrivileges.ChangeCountSubmit);
        var own = access.ReachOf(user, PortalPrivileges.ChangeCountSubmitOwn);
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

    private static async Task<IReadOnlyList<ChangeCountStoreDto>> StoreStatesAsync(IReadOnlyList<Portal.Infrastructure.Messaging.StoreRecord> stores, DateOnly today, PortalDbContext db, CancellationToken ct)
    {
        var ids = stores.Select(s => s.StoreId).ToList();
        var registers = await CountableRegisters.OfStoresAsync(db, ids, ct);
        var registerIds = registers.Values.SelectMany(r => r).Select(r => r.Id).ToList();
        var last = await db.ChangeCounts.AsNoTracking().Where(c => c.RegisterId != null && registerIds.Contains(c.RegisterId.Value)).GroupBy(c => c.RegisterId!.Value)
            .Select(g => new { g.Key, Day = g.Max(c => c.Day) }).ToDictionaryAsync(g => g.Key, g => g.Day, ct);
        return [.. stores.Select(s =>
        {
            var own = (registers.GetValueOrDefault(s.StoreId) ?? []).Select(r => new ChangeCountRegisterDto(r.Id, r.Name, last.TryGetValue(r.Id, out var day) && day == today, last.TryGetValue(r.Id, out var d) ? d : null)).ToList();
            return new ChangeCountStoreDto(s.StoreId, s.StoreNumber, s.Name, own.Count > 0 && own.All(r => r.CountedToday), own.Count == 0 ? null : own.Max(r => r.LastDay), own);
        })];
    }

    /// <summary>The open stores the privilege reaches (without any reach nothing), by store number. History also wants closed ones.</summary>
    private static async Task<List<Portal.Infrastructure.Messaging.StoreRecord>> StoresInReachAsync(PrivilegeReach? reach, PortalDbContext db, CancellationToken ct, bool includeClosed = false)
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

    /// <summary>Who may look and where: the stores of the privilege plus <b>always every store of the districts a person leads</b>. Nobody with neither gets 403.</summary>
    private static async Task<PrivilegeReach> ReadReachAsync(ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, CancellationToken ct)
    {
        var own = access.ReachOf(user, PortalPrivileges.ChangeCountRead);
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
