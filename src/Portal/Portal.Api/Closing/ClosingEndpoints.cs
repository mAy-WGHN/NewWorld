using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.CashRegisters;
using Portal.Api.ChangeCounts;
using Portal.Api.Http;
using Portal.Api.LotteryStocks;
using Portal.Api.MoneyCounts;
using Portal.Core;
using Portal.Core.ChangeCounts;
using Portal.Core.Closing;
using Portal.Core.LotteryStocks;
using Portal.Core.MoneyCounts;
using Portal.Infrastructure;
using Portal.Infrastructure.ChangeCounts;
using Portal.Infrastructure.Closing;
using Portal.Infrastructure.LotteryStocks;
using Portal.Infrastructure.MoneyCounts;
using Shared.Authorization;

namespace Portal.Api.Closing;

/// <summary><c>State</c>: <c>none</c> (no run today), <c>open</c> or <c>done</c>; <c>HasModules</c>: the store shows at least one module (without, no run can start).</summary>
public sealed record ClosingStoreDto(Guid Id, string Number, string Name, string State, bool HasModules);

public sealed record ClosingStoresDto(DateOnly Today, Guid? HomeStoreId, IReadOnlyList<ClosingStoreDto> Stores);

public sealed record ClosingItemDto(Guid Id, string Title, string? Hint, bool Checked, DateTimeOffset? CheckedAt);

/// <summary>A cash register of the store of the run and whether it was counted today (decision 66); shown separately in the money count step.</summary>
public sealed record ClosingRegisterDto(Guid Id, string Name, bool Counted);

/// <summary><c>Registers</c>: for the embedded money count step the active cash registers of the store with today's state (empty for every other module).</summary>
public sealed record ClosingModuleDto(Guid Id, string Name, string Kind, string? EmbeddedKey, string? EmbeddedLabel, bool Done, IReadOnlyList<ClosingItemDto> Items, IReadOnlyList<ClosingRegisterDto> Registers);

public sealed record ClosingRunDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, DateOnly Day, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, bool Completed, bool CanComplete,
    IReadOnlyList<ClosingModuleDto> Modules);

public sealed record SetClosingItemRequest(bool? Checked);

/// <summary>The form of the embedded change money module (the store is the one of the run)</summary>
public sealed record SubmitClosingChangeCountRequest(Dictionary<string, int?>? Rolls, decimal? OtherAmount);

/// <summary>The form of the embedded lottery stock module (values by field key like the page, the store is the one of the run).</summary>
public sealed record SubmitClosingLotteryStockRequest(Dictionary<string, decimal?>? Values);

/// <summary>The form of the embedded money count module (number of notes by field key, the store is the one of the run).</summary>
public sealed record SubmitClosingMoneyCountRequest(Guid? RegisterId, Dictionary<string, decimal?>? Values);

/// <summary>The drawn signature of the closing as a PNG in base64 (a data URL is fine).</summary>
public sealed record SubmitClosingSignatureRequest(string? Signature);

public sealed record ClosingAdminItemDto(Guid Id, string Title, string? Hint);

public sealed record ClosingAdminModuleDto(Guid Id, string Name, string Kind, string? EmbeddedKey, string? EmbeddedLabel, int Position, IReadOnlyList<ClosingAdminItemDto> Items, IReadOnlyList<Guid> StoreIds);

public sealed record SaveClosingItemRequest(Guid? Id, string? Title, string? Hint);

public sealed record SaveClosingModuleRequest(string? Name, string? Kind, string? EmbeddedKey, List<SaveClosingItemRequest>? Items);

public sealed record SetClosingStoresRequest(List<Guid>? StoreIds);

public sealed record SetClosingOrderRequest(List<Guid>? ModuleIds);

public sealed record ClosingEmbeddedTypeDto(string Key, string Label);

public sealed record ClosingManageStoreDto(Guid Id, string Number, string Name);

/// <summary>
/// The closing wizard (docs/ladenschluss.md). For now every signed-in person (<c>closing:run-own</c>) carries out the closing of any open store; the Head Office
/// (<c>closing:manage-modules</c>) maintains the modules and shows them per store. Every module shown is mandatory. A run freezes the modules when it starts.
/// Organisation data (class 1): ticks with time and person, no notes, no pictures.
/// </summary>
public static class ClosingEndpoints
{
    public static WebApplication MapClosingEndpoints(this WebApplication app)
    {
        var run = AppPolicies.Privilege(PortalPrivileges.ClosingRunOwn);
        var manage = AppPolicies.Privilege(PortalPrivileges.ClosingManageModules);

        // ------------------------------------------------------------------ carrying out
        app.MapGet("/api/closing/stores", async (ClaimsPrincipal user, PortalDbContext db, ClosingService service, CancellationToken ct) =>
            {
                var today = service.Today();
                var stores = await db.Stores.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.StoreNumber).ToListAsync(ct);
                var withModules = (await db.ClosingStoreModules.AsNoTracking().Select(s => s.StoreId).Distinct().ToListAsync(ct)).ToHashSet();
                var runs = await db.ClosingRuns.AsNoTracking().Where(r => r.Day == today).ToDictionaryAsync(r => r.StoreId, r => r.CompletedAt != null, ct);
                var home = await db.People.AsNoTracking().Where(p => p.EmployeeId == user.EmployeeIdOrEmpty()).Select(p => p.HomeStoreId).FirstOrDefaultAsync(ct);
                return Answer.Ok(new ClosingStoresDto(
                    today, home,
                    [.. stores.Select(s => new ClosingStoreDto(s.StoreId, s.StoreNumber, s.Name, runs.TryGetValue(s.StoreId, out var done) ? (done ? "done" : "open") : "none", withModules.Contains(s.StoreId)))]));
            })
            .RequireAuthorization(run);

        // Starts today's closing of the store or returns the one under way (or done).
        app.MapPost("/api/closing/stores/{storeId:guid}/run", async (Guid storeId, ClaimsPrincipal user, PortalDbContext db, ClosingService service, CancellationToken ct) =>
            {
                var store = await db.Stores.AsNoTracking().FirstOrDefaultAsync(s => s.StoreId == storeId, ct) ?? throw ApiException.NotFound();
                if (!store.IsActive)
                {
                    throw ApiException.Validation("storeId", "Diese Filiale ist geschlossen.");
                }

                var started = await service.StartAsync(storeId, user.EmployeeIdOrEmpty(), ct)
                    ?? throw ApiException.Conflict("Für diese Filiale sind keine Module für den Ladenschluss eingeblendet.");
                return Answer.Ok(ToDto(await service.StateAsync(started, ct), store));
            })
            .RequireAuthorization(run);

        app.MapGet("/api/closing/runs/{id:guid}", async (Guid id, PortalDbContext db, ClosingService service, CancellationToken ct) =>
                Answer.Ok(await ViewAsync(id, db, service, ct)))
            .RequireAuthorization(run);

        app.MapPut("/api/closing/runs/{id:guid}/items/{itemId:guid}", async (Guid id, Guid itemId, SetClosingItemRequest request, ClaimsPrincipal user, PortalDbContext db, ClosingService service, CancellationToken ct) =>
            {
                if (request.Checked is null)
                {
                    throw ApiException.Validation("checked", Validator.Required);
                }

                switch (await service.SetCheckedAsync(id, itemId, request.Checked.Value, user.EmployeeIdOrEmpty(), ct))
                {
                    case ClosingService.TickResult.NoSuchRun or ClosingService.TickResult.NoSuchItem:
                        throw ApiException.NotFound();
                    case ClosingService.TickResult.Completed:
                        throw ApiException.Conflict("Der Ladenschluss ist schon abgeschlossen.");
                }

                return Answer.Ok(await ViewAsync(id, db, service, ct));
            })
            .RequireAuthorization(run);

        // The embedded change money module: the same service and rules as the page "Wechselgeld zählen" (blind counting, correction, alerts).
        app.MapPost("/api/closing/runs/{id:guid}/change-count", async (Guid id, SubmitClosingChangeCountRequest request, ClaimsPrincipal user, PortalDbContext db, ClosingService service, ChangeCountService counts, CancellationToken ct) =>
            {
                var state = await service.StateAsync(id, ct) ?? throw ApiException.NotFound();
                if (state.Run.CompletedAt is not null)
                {
                    throw ApiException.Conflict("Der Ladenschluss ist schon abgeschlossen.");
                }

                EnsureToday(state.Run, service);
                if (!state.Modules.Any(m => m.Kind == ClosingRules.EmbeddedKind && m.EmbeddedKey == ClosingEmbeddedTypes.ChangeCount))
                {
                    throw ApiException.Conflict("Dieser Ladenschluss enthält keine Wechselgeld-Zählung.");
                }

                var problems = ChangeCountRules.Validate(request.Rolls, request.OtherAmount);
                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var store = await db.Stores.AsNoTracking().FirstAsync(s => s.StoreId == state.Run.StoreId, ct);
                var rolls = request.Rolls!.ToDictionary(r => r.Key, r => r.Value!.Value, StringComparer.Ordinal);
                var result = await counts.SubmitAsync(store.StoreId, $"{store.StoreNumber} {store.Name}", user.EmployeeIdOrEmpty(), rolls, request.OtherAmount!.Value, ct);
                return Answer.Created(new ChangeCountSubmittedDto(result.Count.Id, result.Count.Day, result.Count.CountedAt, result.Correction));
            })
            .RequireAuthorization(run);

        // The embedded lottery stock module: the same service and rules as the page "Losbestand erfassen" (blind, correction).
        app.MapPost("/api/closing/runs/{id:guid}/lottery-stock", async (Guid id, SubmitClosingLotteryStockRequest request, ClaimsPrincipal user, ClosingService service, LotteryStockService stocks, CancellationToken ct) =>
            {
                var state = await service.StateAsync(id, ct) ?? throw ApiException.NotFound();
                if (state.Run.CompletedAt is not null)
                {
                    throw ApiException.Conflict("Der Ladenschluss ist schon abgeschlossen.");
                }

                EnsureToday(state.Run, service);
                if (!state.Modules.Any(m => m.Kind == ClosingRules.EmbeddedKind && m.EmbeddedKey == ClosingEmbeddedTypes.LotteryStock))
                {
                    throw ApiException.Conflict("Dieser Ladenschluss enthält keinen Losbestand.");
                }

                var problems = LotteryStockRules.Validate(request.Values);
                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var result = await stocks.SubmitAsync(state.Run.StoreId, user.EmployeeIdOrEmpty(), request.Values!.ToDictionary(v => v.Key, v => v.Value!.Value, StringComparer.Ordinal), ct);
                return Answer.Created(new LotteryStockSubmittedDto(result.Count.Id, result.Count.Day, result.Count.CountedAt, result.Correction));
            })
            .RequireAuthorization(run);

        // The embedded money count module: the same service and rules as the page "Geldzählung" (blind, correction).
        app.MapPost("/api/closing/runs/{id:guid}/money-count", async (Guid id, SubmitClosingMoneyCountRequest request, ClaimsPrincipal user, PortalDbContext db, ClosingService service, MoneyCountService counts, CancellationToken ct) =>
            {
                var state = await service.StateAsync(id, ct) ?? throw ApiException.NotFound();
                if (state.Run.CompletedAt is not null)
                {
                    throw ApiException.Conflict("Der Ladenschluss ist schon abgeschlossen.");
                }

                EnsureToday(state.Run, service);
                if (!state.Modules.Any(m => m.Kind == ClosingRules.EmbeddedKind && m.EmbeddedKey == ClosingEmbeddedTypes.MoneyCount))
                {
                    throw ApiException.Conflict("Dieser Ladenschluss enthält keine Geldzählung.");
                }

                var problems = MoneyCountRules.Validate(request.Values);
                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var register = await CountableRegisters.EnsureAsync(db, state.Run.StoreId, request.RegisterId, ct);
                var result = await counts.SubmitAsync(state.Run.StoreId, register.Id, user.EmployeeIdOrEmpty(), request.Values!.ToDictionary(v => v.Key, v => v.Value!.Value, StringComparer.Ordinal), ct);
                return Answer.Created(new MoneyCountSubmittedDto(result.Count.Id, result.Count.Day, result.Count.CountedAt, result.Correction));
            })
            .RequireAuthorization(run);

        // The signature: always the last step, only when everything else is done (PNG checked by its content, class 2, only the Head Office opens it).
        app.MapPost("/api/closing/runs/{id:guid}/signature", async (Guid id, SubmitClosingSignatureRequest request, ClaimsPrincipal user, PortalDbContext db, ClosingService service, CancellationToken ct) =>
            {
                var png = Portal.Core.Trainings.TrainingSignatureRules.TryRead(request.Signature, out var problem) ?? throw ApiException.Validation("signature", problem!);
                switch (await service.SignAsync(id, png, user.EmployeeIdOrEmpty(), ct))
                {
                    case ClosingService.SignResult.NoSuchRun:
                        throw ApiException.NotFound();
                    case ClosingService.SignResult.Completed:
                        throw ApiException.Conflict("Der Ladenschluss ist schon abgeschlossen.");
                    case ClosingService.SignResult.NoSignatureModule:
                        throw ApiException.Conflict("Dieser Ladenschluss enthält keine Unterschrift.");
                    case ClosingService.SignResult.NotReady:
                        throw ApiException.Conflict("Die Unterschrift kommt zuletzt. Bitte zuerst alle anderen Schritte erledigen.");
                }

                return Answer.Ok(await ViewAsync(id, db, service, ct));
            })
            .RequireAuthorization(run);

        app.MapPost("/api/closing/runs/{id:guid}/complete", async (Guid id, ClaimsPrincipal user, PortalDbContext db, ClosingService service, CancellationToken ct) =>
            {
                var result = await service.CompleteAsync(id, user.EmployeeIdOrEmpty(), ct) ?? throw ApiException.NotFound();
                if (result.Open.Count > 0)
                {
                    throw ApiException.Validation([.. result.Open.Select(o => new ApiError("items", o.Title is null ? $"Noch offen: {o.ModuleName}" : $"Noch offen: {o.ModuleName} – {o.Title}"))]);
                }

                var store = await db.Stores.AsNoTracking().FirstAsync(s => s.StoreId == result.State.Run.StoreId, ct);
                return Answer.Ok(ToDto(result.State, store));
            })
            .RequireAuthorization(run);

        // ------------------------------------------------------------------ maintaining
        app.MapGet("/api/closing/embedded-types", () =>
                Answer.Ok(ClosingEmbeddedTypes.All.Select(t => new ClosingEmbeddedTypeDto(t.Key, t.Label))))
            .RequireAuthorization(manage);

        app.MapGet("/api/closing/manage/stores", async (PortalDbContext db, CancellationToken ct) =>
                Answer.Ok((await db.Stores.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.StoreNumber).ToListAsync(ct)).Select(s => new ClosingManageStoreDto(s.StoreId, s.StoreNumber, s.Name))))
            .RequireAuthorization(manage);

        app.MapGet("/api/closing/modules", async (PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(await ModulesAsync(db, ct)))
            .RequireAuthorization(manage);

        app.MapPost("/api/closing/modules", async (SaveClosingModuleRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                Validate(request);
                var position = (await db.ClosingModules.Select(m => (int?)m.Position).MaxAsync(ct) ?? -1) + 1;
                var row = new ClosingModuleRecord { Name = request.Name!.Trim(), Kind = request.Kind!, EmbeddedKey = Embedded(request), Position = position };
                row.Items = [.. Items(request).Select((i, index) => new ClosingModuleItemRecord { ModuleId = row.Id, Position = index, Title = i.Title!.Trim(), Hint = Clean(i.Hint) })];
                db.ClosingModules.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created((await ModulesAsync(db, ct)).Single(m => m.Id == row.Id));
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/closing/modules/{id:guid}", async (Guid id, SaveClosingModuleRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await db.ClosingModules.Include(m => m.Items).FirstOrDefaultAsync(m => m.Id == id, ct) ?? throw ApiException.NotFound();
                Validate(request);
                row.Name = request.Name!.Trim();
                row.Kind = request.Kind!;
                row.EmbeddedKey = Embedded(request);

                var wanted = Items(request);
                var keep = wanted.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToHashSet();
                db.ClosingModuleItems.RemoveRange(row.Items.Where(i => !keep.Contains(i.Id)));
                for (var index = 0; index < wanted.Count; index++)
                {
                    var item = wanted[index];
                    var existing = item.Id is { } itemId ? row.Items.FirstOrDefault(i => i.Id == itemId) : null;
                    if (existing is null)
                    {
                        db.ClosingModuleItems.Add(new ClosingModuleItemRecord { ModuleId = id, Position = index, Title = item.Title!.Trim(), Hint = Clean(item.Hint) });
                    }
                    else
                    {
                        existing.Position = index;
                        existing.Title = item.Title!.Trim();
                        existing.Hint = Clean(item.Hint);
                    }
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok((await ModulesAsync(db, ct)).Single(m => m.Id == id));
            })
            .RequireAuthorization(manage);

        // Runs keep their own frozen copy, so deleting a module never changes a run.
        app.MapDelete("/api/closing/modules/{id:guid}", async (Guid id, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await db.ClosingModules.FirstOrDefaultAsync(m => m.Id == id, ct) ?? throw ApiException.NotFound();
                db.ClosingModules.Remove(row);
                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(manage);

        // The order of all modules: the list is the new order (it must name every module once).
        app.MapPut("/api/closing/modules/order", async (SetClosingOrderRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var rows = await db.ClosingModules.ToListAsync(ct);
                var ids = request.ModuleIds ?? [];
                if (ids.Count != rows.Count || ids.Distinct().Count() != ids.Count || rows.Any(r => !ids.Contains(r.Id)))
                {
                    throw ApiException.Validation("moduleIds", "Die Liste muss jedes Modul genau einmal enthalten.");
                }

                for (var index = 0; index < ids.Count; index++)
                {
                    rows.Single(r => r.Id == ids[index]).Position = index;
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(await ModulesAsync(db, ct));
            })
            .RequireAuthorization(manage);

        // Shows the module for exactly these stores (all others hide it).
        app.MapPut("/api/closing/modules/{id:guid}/stores", async (Guid id, SetClosingStoresRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                if (!await db.ClosingModules.AnyAsync(m => m.Id == id, ct))
                {
                    throw ApiException.NotFound();
                }

                var wanted = (request.StoreIds ?? throw ApiException.Validation("storeIds", Validator.Required)).Distinct().ToList();
                var known = await db.Stores.AsNoTracking().Where(s => wanted.Contains(s.StoreId)).Select(s => s.StoreId).ToListAsync(ct);
                if (known.Count != wanted.Count)
                {
                    throw ApiException.Validation("storeIds", "Mindestens eine Filiale gibt es nicht.");
                }

                var current = await db.ClosingStoreModules.Where(s => s.ModuleId == id).ToListAsync(ct);
                db.ClosingStoreModules.RemoveRange(current.Where(c => !wanted.Contains(c.StoreId)));
                foreach (var storeId in wanted.Where(w => current.All(c => c.StoreId != w)))
                {
                    db.ClosingStoreModules.Add(new ClosingStoreModuleRecord { StoreId = storeId, ModuleId = id });
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok((await ModulesAsync(db, ct)).Single(m => m.Id == id));
            })
            .RequireAuthorization(manage);

        return app;
    }

    /// <summary>
    /// The embedded counts are booked on today, so only today's run takes them. Ticking, signing and completing stay open for an older
    /// run: a closing may end after midnight.
    /// </summary>
    private static void EnsureToday(ClosingRunRecord run, ClosingService service)
    {
        if (run.Day != service.Today())
        {
            throw ApiException.Conflict("Dieser Ladenschluss ist von einem früheren Tag. Bitte die Filiale neu öffnen.");
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static List<SaveClosingItemRequest> Items(SaveClosingModuleRequest request) =>
        request.Kind == ClosingRules.ChecklistKind ? request.Items ?? [] : [];

    private static string? Embedded(SaveClosingModuleRequest request) => request.Kind == ClosingRules.EmbeddedKind ? request.EmbeddedKey : null;

    private static void Validate(SaveClosingModuleRequest request)
    {
        var problems = ClosingRules.Validate(request.Name, request.Kind, request.EmbeddedKey, request.Items?.Select(i => (i.Title, i.Hint)).ToList());
        if (problems.Count > 0)
        {
            throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
        }
    }

    private static async Task<List<ClosingAdminModuleDto>> ModulesAsync(PortalDbContext db, CancellationToken ct)
    {
        var modules = ClosingRules.SignatureLast(await db.ClosingModules.AsNoTracking().Include(m => m.Items).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync(ct), m => m.EmbeddedKey); // the signature is always last
        var stores = (await db.ClosingStoreModules.AsNoTracking().ToListAsync(ct)).GroupBy(s => s.ModuleId).ToDictionary(g => g.Key, g => g.Select(s => s.StoreId).Order().ToList());
        return [.. modules.Select(m => new ClosingAdminModuleDto(
            m.Id, m.Name, m.Kind, m.EmbeddedKey, m.EmbeddedKey is null ? null : ClosingEmbeddedTypes.Label(m.EmbeddedKey), m.Position,
            [.. m.Items.OrderBy(i => i.Position).ThenBy(i => i.Id).Select(i => new ClosingAdminItemDto(i.Id, i.Title, i.Hint))],
            stores.GetValueOrDefault(m.Id) ?? []))];
    }

    private static async Task<ClosingRunDto> ViewAsync(Guid id, PortalDbContext db, ClosingService service, CancellationToken ct)
    {
        var state = await service.StateAsync(id, ct) ?? throw ApiException.NotFound();
        var store = await db.Stores.AsNoTracking().FirstAsync(s => s.StoreId == state.Run.StoreId, ct);
        return ToDto(state, store);
    }

    private static ClosingRunDto ToDto(ClosingRunState state, Portal.Infrastructure.Messaging.StoreRecord store) =>
        new(
            state.Run.Id, state.Run.StoreId, store.StoreNumber, store.Name, state.Run.Day, state.Run.StartedAt, state.Run.CompletedAt, state.Run.CompletedAt is not null,
            state.Run.CompletedAt is null && state.Open().Count == 0,
            [.. state.Modules.Select(m => new ClosingModuleDto(
                m.Id, m.Name, m.Kind, m.EmbeddedKey, m.EmbeddedKey is null ? null : ClosingEmbeddedTypes.Label(m.EmbeddedKey), state.IsDone(m),
                [.. m.Items.Select(i => new ClosingItemDto(i.Id, i.Title, i.Hint, state.Ticked.ContainsKey(i.Id), state.Ticked.TryGetValue(i.Id, out var at) ? at : null))],
                RegistersOf(state, m)))]);

    private static IReadOnlyList<ClosingRegisterDto> RegistersOf(ClosingRunState state, ClosingSnapshotModule module) => module.EmbeddedKey switch
    {
        ClosingEmbeddedTypes.MoneyCount => [.. state.Registers.Select(r => new ClosingRegisterDto(r.Id, r.Name, r.MoneyCounted))],
        _ => [],
    };
}
