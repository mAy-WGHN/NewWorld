using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Infrastructure;
using Portal.Infrastructure.CashRegisters;
using Shared.Authorization;

namespace Portal.Api.StoreRegisters;

public sealed record StoreRegisterStoreDto(Guid Id, string Number, string Name, string? Code);

/// <summary><c>Kind</c>: <c>register</c> or <c>keybox</c>.</summary>
public sealed record StoreRegisterDto(Guid Id, Guid StoreId, string StoreNumber, string StoreName, string Name, string Kind, bool Active);

/// <summary><c>Items</c>: the cash registers and key boxes; <c>Keys</c>: the digital keys with their holders (decision 67, own table, no seal and no count).</summary>
public sealed record StoreRegisterListDto(IReadOnlyList<StoreRegisterStoreDto> Stores, IReadOnlyList<StoreRegisterDto> Items, IReadOnlyList<Portal.Api.StoreKeys.StoreKeyDto> Keys);

/// <summary>Creating: store, name and kind (<c>register</c> or <c>keybox</c>); the kind is fixed afterwards.</summary>
public sealed record CreateStoreRegisterRequest(Guid? StoreId, string? Name, string? Kind);

/// <summary>Changing: a new name and/or <c>Active</c> (false deactivates, true activates again); what is left out stays.</summary>
public sealed record UpdateStoreRegisterRequest(string? Name, bool? Active);

/// <summary>
/// "Filialen" under Verwalten (decision 66): which cash registers (with their names) and which key box a store has. BC does not know it, so it is master
/// data kept here; the seals (Kassenregister), the change money and the money count are kept per entry. One privilege (<c>storeregister:manage</c>),
/// scopable by store. Entries are only deactivated, never deleted (history and counts keep them); a name is unique per store; a store has at most one
/// active key box. Organisation data (class 1); every step also goes into the history of the Kassenregister.
/// </summary>
public static class StoreRegisterEndpoints
{
    private const int MaxNameLength = 100;

    public static WebApplication MapStoreRegisterEndpoints(this WebApplication app)
    {
        var manage = AppPolicies.Privilege(PortalPrivileges.StoreRegisterManage);

        app.MapGet("/api/store-registers", async (Guid? storeId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.StoreRegisterManage);
                var stores = await StoresInReachAsync(reach, db, ct);
                var byStore = stores.ToDictionary(s => s.StoreId);
                var ids = byStore.Keys.ToList();
                var query = db.CashRegisters.AsNoTracking().Where(r => ids.Contains(r.StoreId));
                if (storeId is { } only)
                {
                    query = query.Where(r => r.StoreId == only);
                }

                var rows = await query.ToListAsync(ct);
                var codes = await db.StoreCodes.AsNoTracking().Where(c => ids.Contains(c.StoreId)).ToDictionaryAsync(c => c.StoreId, c => c.Code, ct);
                return Answer.Ok(new StoreRegisterListDto(
                    [.. stores.Select(s => new StoreRegisterStoreDto(s.StoreId, s.StoreNumber, s.Name, codes.GetValueOrDefault(s.StoreId)))],
                    [.. rows.OrderBy(r => byStore[r.StoreId].StoreNumber, StringComparer.Ordinal).ThenBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => ToDto(r, byStore[r.StoreId]))],
                    await Portal.Api.StoreKeys.StoreKeyEndpoints.ForStoresAsync(db, ids, storeId, calendar, ct)));
            })
            .RequireAuthorization(manage);

        app.MapPost("/api/store-registers", async (CreateStoreRegisterRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var validator = new Validator();
                if (request.StoreId is null)
                {
                    validator.Add("storeId", Validator.Required);
                }

                var kind = CashRegisterKinds.Parse(request.Kind);
                if (kind is null)
                {
                    validator.Add("kind", "Bitte die Art angeben (Kasse oder Schlüsselbehälter).");
                }

                validator.RequiredText("name", request.Name, MaxNameLength);
                validator.ThrowIfInvalid();

                var name = request.Name!.Trim();
                var store = await EnsureStoreAsync(request.StoreId!.Value, access.ReachOf(user, PortalPrivileges.StoreRegisterManage), db, ct);
                await EnsureUniqueAsync(db, store.StoreId, name, except: null, ct);
                if (kind == CashRegisterKind.KeyBox)
                {
                    await EnsureNoKeyBoxAsync(db, store.StoreId, except: null, ct);
                }

                var now = clock.GetUtcNow();
                var me = user.EmployeeIdOrEmpty();
                var row = new CashRegisterRecord { StoreId = store.StoreId, Name = name, Kind = kind!.Value, LastRecordedAt = now, LastRecordedBy = me, CreatedAt = now, StateChangedAt = now, StateChangedBy = me };
                db.CashRegisters.Add(row);
                db.CashRegisterEvents.Add(Event(row, CashRegisterEventKind.Recorded, now, me));
                await SaveAsync(db, ct);
                return Answer.Created(ToDto(row, store));
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/store-registers/{id:guid}", async (Guid id, UpdateStoreRegisterRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var validator = new Validator();
                if (request.Name is null && request.Active is null)
                {
                    validator.Add("name", "Bitte einen neuen Namen oder den Zustand angeben.");
                }

                if (request.Name is not null)
                {
                    validator.RequiredText("name", request.Name, MaxNameLength);
                }

                validator.ThrowIfInvalid();

                var row = await db.CashRegisters.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw ApiException.NotFound();
                var reach = access.ReachOf(user, PortalPrivileges.StoreRegisterManage);
                if (reach is null || (!reach.Unrestricted && !reach.StoreIds.Contains(row.StoreId)))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("update"));
                }

                var store = await db.Stores.AsNoTracking().SingleAsync(s => s.StoreId == row.StoreId, ct);
                var now = clock.GetUtcNow();
                var me = user.EmployeeIdOrEmpty();
                var step = 0;

                if (request.Name is not null && request.Name.Trim() != row.Name)
                {
                    var name = request.Name.Trim();
                    await EnsureUniqueAsync(db, row.StoreId, name, except: id, ct);
                    row.Name = name;
                    row.LastRecordedAt = now;
                    row.LastRecordedBy = me;
                    db.CashRegisterEvents.Add(Event(row, CashRegisterEventKind.Changed, now.AddMicroseconds(step++), me));
                }

                if (request.Active is { } active && active != row.IsActive)
                {
                    if (active && row.Kind == CashRegisterKind.KeyBox)
                    {
                        await EnsureNoKeyBoxAsync(db, row.StoreId, except: id, ct);
                    }

                    row.IsActive = active;
                    row.LastRecordedAt = now;
                    row.LastRecordedBy = me;

                    // deactivated = not under seal any more: "Deleted" in the history reads "deaktiviert"; activating records it again
                    db.CashRegisterEvents.Add(Event(row, active ? CashRegisterEventKind.Recorded : CashRegisterEventKind.Deleted, now.AddMicroseconds(step), me));
                }

                await SaveAsync(db, ct);
                return Answer.Ok(ToDto(row, store));
            })
            .RequireAuthorization(manage);

        return app;
    }

    private static StoreRegisterDto ToDto(CashRegisterRecord r, Portal.Infrastructure.Messaging.StoreRecord store) =>
        new(r.Id, r.StoreId, store.StoreNumber, store.Name, r.Name, CashRegisterKinds.Key(r.Kind), r.IsActive);

    private static CashRegisterEventRecord Event(CashRegisterRecord row, CashRegisterEventKind kind, DateTimeOffset at, Guid by) =>
        new() { StoreId = row.StoreId, RegisterId = row.Id, RegisterName = row.Name, Kind = kind, At = at, By = by };

    /// <summary>The open stores the privilege reaches (without any reach nothing), by store number.</summary>
    private static async Task<List<Portal.Infrastructure.Messaging.StoreRecord>> StoresInReachAsync(PrivilegeReach? reach, PortalDbContext db, CancellationToken ct)
    {
        if (reach is null)
        {
            return [];
        }

        var query = db.Stores.AsNoTracking().Where(s => s.IsActive);
        if (!reach.Unrestricted)
        {
            var ids = reach.StoreIds.ToArray();
            query = query.Where(s => ids.Contains(s.StoreId));
        }

        return await query.OrderBy(s => s.StoreNumber).ToListAsync(ct);
    }

    /// <summary>The store must be in reach (403), exist (404) and be open (422).</summary>
    internal static async Task<Portal.Infrastructure.Messaging.StoreRecord> EnsureStoreAsync(Guid storeId, PrivilegeReach? reach, PortalDbContext db, CancellationToken ct)
    {
        if (reach is null || (!reach.Unrestricted && !reach.StoreIds.Contains(storeId)))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("create"));
        }

        var store = await db.Stores.AsNoTracking().FirstOrDefaultAsync(s => s.StoreId == storeId, ct) ?? throw ApiException.NotFound();
        return store.IsActive ? store : throw ApiException.Validation("storeId", "Diese Filiale ist geschlossen.");
    }

    private static async Task EnsureUniqueAsync(PortalDbContext db, Guid storeId, string name, Guid? except, CancellationToken ct)
    {
        // a few entries per store: compared in memory, case-insensitive (deactivated ones count, the database index is unique over all)
        var names = await db.CashRegisters.AsNoTracking().Where(r => r.StoreId == storeId && r.Id != except).Select(r => r.Name).ToListAsync(ct);
        if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("In dieser Filiale gibt es schon eine Kasse oder einen Schlüsselbehälter mit diesem Namen.");
        }
    }

    private static async Task EnsureNoKeyBoxAsync(PortalDbContext db, Guid storeId, Guid? except, CancellationToken ct)
    {
        if (await db.CashRegisters.AsNoTracking().AnyAsync(r => r.StoreId == storeId && r.Id != except && r.IsActive && r.Kind == CashRegisterKind.KeyBox, ct))
        {
            throw ApiException.Conflict("Diese Filiale hat schon einen Schlüsselbehälter.");
        }
    }

    private static async Task SaveAsync(PortalDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw ApiException.Conflict("In dieser Filiale gibt es schon eine Kasse oder einen Schlüsselbehälter mit diesem Namen.");
        }
    }
}
