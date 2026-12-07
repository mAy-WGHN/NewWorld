using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Core.Closing;
using Portal.Infrastructure;
using Portal.Infrastructure.Closing;
using Portal.Infrastructure.Logbook;
using Shared.Authorization;

namespace Portal.Api.Closing;

public sealed record ClosingTodayDto(int Expected, int Completed, int Started, int NotYet);

public sealed record ClosingRangeDto(int Evaluated, int Completed, int Started, int Missed, int? CompletedPercent);

public sealed record ClosingStoreStatDto(Guid StoreId, string Number, string Name, int Evaluated, int Completed, int Started, int Missed, int? CompletedPercent, string TodayState);

public sealed record ClosingDayStatDto(DateOnly Day, int Expected, int Completed, int Started, int Missed, int NotYet);

/// <summary>A run of the list: <c>NeedsSignature</c> says the store had the signature step, <c>SignedAt</c>/<c>SignedBy</c> who signed (the picture itself is opened separately).</summary>
public sealed record ClosingRunStatDto(
    Guid Id, Guid StoreId, string Number, string Name, DateOnly Day, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, string? CompletedBy, bool Completed, bool NeedsSignature,
    DateTimeOffset? SignedAt, string? SignedBy);

public sealed record ClosingStatisticsDto(
    DateOnly Today, DateOnly From, DateOnly To, ClosingTodayDto TodayStat, ClosingRangeDto Range, IReadOnlyList<ClosingStoreStatDto> Stores, IReadOnlyList<ClosingDayStatDto> Days,
    IReadOnlyList<ClosingRunStatDto> Runs);

/// <summary>
/// The statistics of the closing wizard (tab "Ladenschluss" of the statistics, decision 59 and docs/ladenschluss.md): how many stores did the closing, only began it or
/// did nothing, by day and by store, and the runs with the signature. Reading needs <c>closing:read-statistics</c> (scopable by store; the leaders of a district always see
/// their stores). The signature picture is class 2: the same reach, or the Head Office that maintains the modules.
/// </summary>
public static class ClosingStatisticsEndpoints
{
    private const int MaxRuns = 500;

    public static WebApplication MapClosingStatisticsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/closing/statistics", async (DateOnly? from, DateOnly? to, Guid? storeId, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, ClosingService service, CancellationToken ct) =>
            {
                var reach = await ReadReachAsync(user, access, structures, ct) ?? throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                if (storeId is { } one && !reach.Unrestricted && !reach.StoreIds.Contains(one))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var today = service.Today();
                var (since, until) = ClosingStatistics.Range(from, to, today);

                var stores = await db.Stores.AsNoTracking().Where(s => reach.Unrestricted || reach.StoreIds.Contains(s.StoreId)).OrderBy(s => s.StoreNumber).ToListAsync(ct);
                var withModules = await db.ClosingStoreModules.AsNoTracking().Select(m => m.StoreId).Distinct().ToListAsync(ct);
                var obligated = stores.Where(s => s.IsActive && withModules.Contains(s.StoreId) && (storeId is null || s.StoreId == storeId)).ToList();
                var obligatedIds = obligated.Select(s => s.StoreId).ToList();

                var storeIds = stores.Where(s => storeId is null || s.StoreId == storeId).Select(s => s.StoreId).ToList();
                var runs = await db.ClosingRuns.AsNoTracking().Where(r => storeIds.Contains(r.StoreId) && r.Day >= since && r.Day <= until).OrderByDescending(r => r.Day).ThenBy(r => r.StartedAt).ToListAsync(ct);
                var facts = runs.Select(r => new ClosingRunFact(r.StoreId, r.Day, r.CompletedAt is not null)).ToList();

                var perStore = ClosingStatistics.PerStore(obligatedIds, facts, since, until, today);
                var perDay = ClosingStatistics.PerDay(obligatedIds, facts, since, until, today);
                var byStore = obligated.ToDictionary(s => s.StoreId);

                var todayStat = perDay.FirstOrDefault(d => d.Day == today);
                var rangeTotals = new ClosingRangeDto(
                    perStore.Sum(s => s.Evaluated), perStore.Sum(s => s.Completed), perStore.Sum(s => s.Started), perStore.Sum(s => s.Missed),
                    Percent(perStore.Sum(s => s.Completed), perStore.Sum(s => s.Evaluated)));

                var shown = runs.Take(MaxRuns).ToList();
                var runIds = shown.Select(r => r.Id).ToList();
                var signatures = await db.ClosingRunSignatures.AsNoTracking().Where(s => runIds.Contains(s.RunId)).Select(s => new { s.RunId, s.SignedAt, s.SignedBy }).ToDictionaryAsync(s => s.RunId, ct);
                var peopleIds = shown.Select(r => r.CompletedBy ?? Guid.Empty).Concat(signatures.Values.Select(s => s.SignedBy)).Distinct().ToList();
                var names = await db.People.AsNoTracking().Where(p => peopleIds.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                var storeById = stores.ToDictionary(s => s.StoreId);

                return Answer.Ok(new ClosingStatisticsDto(
                    today, since, until,
                    todayStat is null ? new ClosingTodayDto(obligatedIds.Count, 0, 0, 0) : new ClosingTodayDto(todayStat.Expected, todayStat.Completed, todayStat.Started, todayStat.NotYet),
                    rangeTotals,
                    [.. perStore.Select(s => new ClosingStoreStatDto(s.StoreId, byStore[s.StoreId].StoreNumber, byStore[s.StoreId].Name, s.Evaluated, s.Completed, s.Started, s.Missed, Percent(s.Completed, s.Evaluated), s.TodayState))
                        .OrderBy(s => s.CompletedPercent ?? 101).ThenBy(s => s.Number, StringComparer.Ordinal)],
                    [.. perDay.Select(d => new ClosingDayStatDto(d.Day, d.Expected, d.Completed, d.Started, d.Missed, d.NotYet)).OrderByDescending(d => d.Day)],
                    [.. shown.Select(r =>
                    {
                        signatures.TryGetValue(r.Id, out var signature);
                        var store = storeById[r.StoreId];
                        return new ClosingRunStatDto(
                            r.Id, r.StoreId, store.StoreNumber, store.Name, r.Day, r.StartedAt, r.CompletedAt, r.CompletedBy is { } by ? names.GetValueOrDefault(by) : null, r.CompletedAt is not null, NeedsSignature(r),
                            signature?.SignedAt, signature is null ? null : names.GetValueOrDefault(signature.SignedBy));
                    })]));
            })
            .RequireAuthorization();

        // The picture of a signature: only the people who may read the statistics of the store of the run, and the Head Office that maintains the modules.
        app.MapGet("/api/closing/runs/{id:guid}/signature", async (Guid id, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, HttpContext http, PortalDbContext db, CancellationToken ct) =>
            {
                var storeId = await db.ClosingRuns.AsNoTracking().Where(r => r.Id == id).Select(r => (Guid?)r.StoreId).FirstOrDefaultAsync(ct);
                var reach = await ReadReachAsync(user, access, structures, ct);
                var manages = access.ReachOf(user, PortalPrivileges.ClosingManageModules) is not null;
                if (reach is null && !manages)
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                if (storeId is null || (!manages && !reach!.Unrestricted && !reach.StoreIds.Contains(storeId.Value)))
                {
                    throw ApiException.NotFound("Es gibt keine Unterschrift.");
                }

                var signature = await db.ClosingRunSignatures.AsNoTracking().FirstOrDefaultAsync(s => s.RunId == id, ct) ?? throw ApiException.NotFound("Es gibt keine Unterschrift.");
                http.Response.Headers.XContentTypeOptions = "nosniff";
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.File(signature.Png, "image/png");
            })
            .RequireAuthorization();

        return app;
    }

    private static int? Percent(int part, int whole) => whole == 0 ? null : (int)Math.Round(part * 100.0 / whole, MidpointRounding.AwayFromZero);

    /// <summary>Whether the run had the signature step (looked up in the frozen modules of the run).</summary>
    private static bool NeedsSignature(ClosingRunRecord run)
    {
        var modules = JsonSerializer.Deserialize<List<ClosingSnapshotModule>>(run.SnapshotJson) ?? [];
        return modules.Any(m => m.Kind == ClosingRules.EmbeddedKind && ClosingRules.IsSignature(m.EmbeddedKey));
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    /// <summary>The stores a person may see: the reach of the right plus the stores of the districts they lead; <c>null</c> if neither.</summary>
    private static async Task<PrivilegeReach?> ReadReachAsync(ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, CancellationToken ct)
    {
        var own = access.ReachOf(user, PortalPrivileges.ClosingReadStatistics);
        if (own is { Unrestricted: true })
        {
            return own;
        }

        var district = CashRegisterReach.DistrictStores(await structures.LoadAsync(ct), Me(user));
        if (own is null && district.Count == 0)
        {
            return null;
        }

        return PrivilegeReach.Stores((own?.StoreIds ?? new HashSet<Guid>()).Concat(district), own?.EmployeeIds ?? new HashSet<Guid>());
    }
}
