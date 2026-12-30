using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.StoreKeys;
using Portal.Infrastructure;
using Portal.Infrastructure.StoreKeys;
using Shared.Authorization;

namespace Portal.Api.StoreKeys;

public sealed record StoreKeyPersonDto(Guid Id, string Name, bool Left);

/// <summary>A handover that waits for the confirmation of the recipient.</summary>
public sealed record StoreKeyPendingDto(Guid Id, Guid ToId, string? ToName, DateTimeOffset RequestedAt);

/// <summary>A digital key with its holder (<c>null</c> if nobody holds it) and the open handover, if any.</summary>
public sealed record StoreKeyDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, string Name, bool Active, StoreKeyPersonDto? Holder, DateTimeOffset? HolderSince, StoreKeyPendingDto? Pending);

/// <summary>A key that is handed over to the person and waits for their confirmation.</summary>
public sealed record StoreKeyIncomingDto(Guid TransferId, Guid KeyId, string KeyName, Guid StoreId, string StoreNumber, string StoreName, Guid FromId, string? FromName, DateTimeOffset RequestedAt);

public sealed record StoreKeyMineDto(IReadOnlyList<StoreKeyDto> Held, IReadOnlyList<StoreKeyIncomingDto> Incoming);

/// <summary><c>Status</c>: <c>Pending</c>, <c>Accepted</c>, <c>Declined</c>, <c>Cancelled</c> or <c>Assigned</c>. A name is <c>null</c> for an erased person.</summary>
public sealed record StoreKeyTransferDto(Guid Id, string Status, Guid? FromId, string? FromName, Guid ToId, string? ToName, DateTimeOffset RequestedAt, string? RequestedByName, DateTimeOffset? RespondedAt);

public sealed record StoreKeyPersonSearchDto(Guid Id, string Name, string PersonnelNumber);

/// <summary>A new key: store, name and, optionally, who holds it (<c>HolderId</c>).</summary>
public sealed record CreateStoreKeyRequest(Guid? StoreId, string? Name, Guid? HolderId);

/// <summary>Changing: a new name and/or <c>Active</c>; what is left out stays.</summary>
public sealed record UpdateStoreKeyRequest(string? Name, bool? Active);

public sealed record AssignStoreKeyRequest(Guid? EmployeeId);

public sealed record HandOverStoreKeyRequest(Guid? ToEmployeeId);

/// <summary>
/// Digital keys (decision 67): the digital counterpart of the physical key to open and close a store. It says who holds the physical key; the holder hands it
/// over in the portal together with the physical key, and the <b>recipient has to confirm</b> before the key changes hands (until then the holder stays
/// responsible). The Head Office maintains the keys under Verwalten (<c>storeregister:manage</c>: create, rename, deactivate, assign a holder at once for the
/// first holder or a correction). Everybody sees and hands over their own keys (<c>storekey:handover-own</c>); <c>storekey:read</c> shows who holds which
/// key of a store and the history. Organisation data (class 1), no new message; the notifications carry no data. Keys are only deactivated, never deleted.
/// </summary>
public static class StoreKeyEndpoints
{
    private const int MaxNameLength = 100;
    private const int MaxPeople = 20;
    private const int MaxHistory = 200;

    public static WebApplication MapStoreKeyEndpoints(this WebApplication app)
    {
        var manage = AppPolicies.Privilege(PortalPrivileges.StoreRegisterManage);
        var read = AppPolicies.Privilege(PortalPrivileges.StoreKeyRead);
        var own = AppPolicies.Privilege(PortalPrivileges.StoreKeyHandoverOwn);

        // ---- the Head Office maintains the keys (Verwalten > Filialen; the list comes with GET /api/store-registers)

        app.MapPost("/api/store-keys", async (CreateStoreKeyRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var validator = new Validator();
                if (request.StoreId is null)
                {
                    validator.Add("storeId", Validator.Required);
                }

                validator.RequiredText("name", request.Name, MaxNameLength);
                validator.ThrowIfInvalid();

                var store = await Portal.Api.StoreRegisters.StoreRegisterEndpoints.EnsureStoreAsync(request.StoreId!.Value, access.ReachOf(user, PortalPrivileges.StoreRegisterManage), db, ct);
                var name = request.Name!.Trim();
                await EnsureUniqueAsync(db, store.StoreId, name, except: null, ct);
                var holder = request.HolderId is { } holderId ? await EnsurePersonAsync(db, holderId, "holderId", calendar, ct) : null;

                var now = clock.GetUtcNow();
                var me = user.EmployeeIdOrEmpty();
                var key = new StoreKeyRecord { StoreId = store.StoreId, Name = name, CreatedAt = now };
                db.StoreKeys.Add(key);
                if (holder is not null)
                {
                    Assign(db, key, holder.EmployeeId, now, me);
                }

                await SaveAsync(db, ct);
                return Answer.Created((await ToDtosAsync(db, [key], calendar, ct)).Single());
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/store-keys/{id:guid}", async (Guid id, UpdateStoreKeyRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, StoreKeyNotifier notifier, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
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

                var key = await db.StoreKeys.FirstOrDefaultAsync(k => k.Id == id, ct) ?? throw ApiException.NotFound();
                EnsureManageReach(access.ReachOf(user, PortalPrivileges.StoreRegisterManage), key.StoreId, "update");
                var now = clock.GetUtcNow();
                var me = user.EmployeeIdOrEmpty();

                if (request.Name is not null && request.Name.Trim() != key.Name)
                {
                    var name = request.Name.Trim();
                    await EnsureUniqueAsync(db, key.StoreId, name, except: id, ct);
                    key.Name = name;
                }

                if (request.Active is { } active && active != key.IsActive)
                {
                    key.IsActive = active;
                    if (!active)
                    {
                        await WithdrawPendingAsync(db, notifier, key.Id, now, me, ct);
                    }
                }

                await SaveAsync(db, ct);
                return Answer.Ok((await ToDtosAsync(db, [key], calendar, ct)).Single());
            })
            .RequireAuthorization(manage);

        app.MapPost("/api/store-keys/{id:guid}/assign", async (Guid id, AssignStoreKeyRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, StoreKeyNotifier notifier, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                if (request.EmployeeId is null)
                {
                    throw ApiException.Validation("employeeId", Validator.Required);
                }

                var key = await db.StoreKeys.FirstOrDefaultAsync(k => k.Id == id, ct) ?? throw ApiException.NotFound();
                EnsureManageReach(access.ReachOf(user, PortalPrivileges.StoreRegisterManage), key.StoreId, "update");
                if (!key.IsActive)
                {
                    throw ApiException.Conflict("Dieser Schlüssel ist deaktiviert.");
                }

                var person = await EnsurePersonAsync(db, request.EmployeeId.Value, "employeeId", calendar, ct);
                if (key.HolderId == person.EmployeeId)
                {
                    throw ApiException.Conflict("Diese Person hat den Schlüssel schon.");
                }

                var now = clock.GetUtcNow();
                var me = user.EmployeeIdOrEmpty();
                await WithdrawPendingAsync(db, notifier, key.Id, now, me, ct);
                Assign(db, key, person.EmployeeId, now.AddMicroseconds(1), me);
                await SaveAsync(db, ct);
                return Answer.Ok((await ToDtosAsync(db, [key], calendar, ct)).Single());
            })
            .RequireAuthorization(manage);

        // ---- who holds which key (storekey:read), with the history

        app.MapGet("/api/store-keys", async (Guid? storeId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.StoreKeyRead);
                var query = db.StoreKeys.AsNoTracking().AsQueryable();
                if (reach is null)
                {
                    query = query.Where(_ => false);
                }
                else if (!reach.Unrestricted)
                {
                    var ids = reach.StoreIds.ToArray();
                    query = query.Where(k => ids.Contains(k.StoreId));
                }

                if (storeId is { } only)
                {
                    query = query.Where(k => k.StoreId == only);
                }

                return Answer.Ok(await ToDtosAsync(db, await query.ToListAsync(ct), calendar, ct));
            })
            .RequireAuthorization(read);

        app.MapGet("/api/store-keys/{id:guid}/history", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var key = await db.StoreKeys.AsNoTracking().FirstOrDefaultAsync(k => k.Id == id, ct) ?? throw ApiException.NotFound();
                var reach = access.ReachOf(user, PortalPrivileges.StoreKeyRead);
                if (reach is null || (!reach.Unrestricted && !reach.StoreIds.Contains(key.StoreId)))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var rows = await db.StoreKeyTransfers.AsNoTracking().Where(t => t.KeyId == id).OrderByDescending(t => t.RequestedAt).Take(MaxHistory).ToListAsync(ct);
                var names = await NamesAsync(db, rows.SelectMany(t => new[] { t.FromId ?? Guid.Empty, t.ToId, t.RequestedBy }), ct);
                return Answer.Ok(rows.Select(t => new StoreKeyTransferDto(
                    t.Id, t.Status.ToString(), t.FromId, t.FromId is { } f ? names.GetValueOrDefault(f) : null, t.ToId, names.GetValueOrDefault(t.ToId), t.RequestedAt,
                    names.GetValueOrDefault(t.RequestedBy), t.RespondedAt)));
            })
            .RequireAuthorization(read);

        // ---- everybody: the own keys, handing over, confirming

        app.MapGet("/api/store-keys/mine", async (ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var held = await db.StoreKeys.AsNoTracking().Where(k => k.HolderId == me && k.IsActive).ToListAsync(ct);
                var heldDtos = await ToDtosAsync(db, held, calendar, ct);

                var pending = await db.StoreKeyTransfers.AsNoTracking().Where(t => t.ToId == me && t.Status == StoreKeyTransferStatus.Pending).OrderBy(t => t.RequestedAt).ToListAsync(ct);
                var keyIds = pending.Select(t => t.KeyId).ToList();
                var keys = await db.StoreKeys.AsNoTracking().Where(k => keyIds.Contains(k.Id) && k.IsActive).ToDictionaryAsync(k => k.Id, ct);
                var stores = await StoresAsync(db, keys.Values.Select(k => k.StoreId), ct);
                var names = await NamesAsync(db, pending.Select(t => t.FromId ?? Guid.Empty), ct);
                var incoming = pending.Where(t => keys.ContainsKey(t.KeyId)).Select(t =>
                {
                    var key = keys[t.KeyId];
                    var store = stores[key.StoreId];
                    return new StoreKeyIncomingDto(t.Id, key.Id, key.Name, key.StoreId, store.StoreNumber, store.Name, t.FromId ?? Guid.Empty, t.FromId is { } f ? names.GetValueOrDefault(f) : null, t.RequestedAt);
                }).ToList();
                return Answer.Ok(new StoreKeyMineDto(heldDtos, incoming));
            })
            .RequireAuthorization(own);

        // Everybody of a store sees who holds its keys (the main store of the person; nothing without one). Open handovers stay private to those involved.
        app.MapGet("/api/store-keys/own-store", async (ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var home = await db.People.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => p.HomeStoreId).FirstOrDefaultAsync(ct);
                if (home is not { } storeId)
                {
                    return Answer.Ok(Array.Empty<StoreKeyDto>());
                }

                var keys = await db.StoreKeys.AsNoTracking().Where(k => k.StoreId == storeId && k.IsActive).ToListAsync(ct);
                var dtos = await ToDtosAsync(db, keys, calendar, ct);
                return Answer.Ok(dtos.Select(k => k with { Pending = null }).ToList());
            })
            .RequireAuthorization(own);

        // The people to hand a key to or to assign it to: search by name or personnel number in the copy of the employees (not those who have left; oneself only for the administration assigning a holder: includeMe).
        // For everybody who hands over keys and for the Head Office that assigns holders (either privilege is enough).
        app.MapGet("/api/store-keys/people", async (string? query, bool? includeMe, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var canManage = access.ReachOf(user, PortalPrivileges.StoreRegisterManage) is not null;
                if (access.ReachOf(user, PortalPrivileges.StoreKeyHandoverOwn) is null && !canManage)
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var text = (query ?? string.Empty).Trim();
                if (text.Length < 2)
                {
                    return Answer.Ok(Array.Empty<StoreKeyPersonSearchDto>());
                }

                var me = user.EmployeeIdOrEmpty();
                var today = calendar.Today;
                // every word has to occur in the name or the personnel number, in any order ("Mustermann Erika", "Erika Mustermann", "Mustermann, Erika", "10099")
                var words = text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();
                var query2 = db.People.AsNoTracking().Where(p => ((includeMe == true && canManage) || p.EmployeeId != me) && (p.ExitDate == null || p.ExitDate >= today));
                foreach (var word in words)
                {
                    var pattern = "%" + word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
                    query2 = query2.Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.PersonnelNumber, pattern, "\\"));
                }

                var people = await query2.OrderBy(p => p.Name).Take(MaxPeople).ToListAsync(ct);
                return Answer.Ok(people.Select(p => new StoreKeyPersonSearchDto(p.EmployeeId, p.Name, p.PersonnelNumber)));
            })
            .RequireAuthorization();

        app.MapPost("/api/store-keys/{id:guid}/handover", async (Guid id, HandOverStoreKeyRequest request, ClaimsPrincipal user, PortalDbContext db, StoreKeyNotifier notifier, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                if (request.ToEmployeeId is null)
                {
                    throw ApiException.Validation("toEmployeeId", Validator.Required);
                }

                var me = user.EmployeeIdOrEmpty();
                var key = await db.StoreKeys.FirstOrDefaultAsync(k => k.Id == id, ct) ?? throw ApiException.NotFound();
                if (key.HolderId != me)
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, "Nur wer den Schlüssel hat, kann ihn übergeben.");
                }

                if (!key.IsActive)
                {
                    throw ApiException.Conflict("Dieser Schlüssel ist deaktiviert.");
                }

                if (request.ToEmployeeId == me)
                {
                    throw ApiException.Validation("toEmployeeId", "Bitte eine andere Person wählen.");
                }

                var to = await EnsurePersonAsync(db, request.ToEmployeeId.Value, "toEmployeeId", calendar, ct);
                if (await db.StoreKeyTransfers.AsNoTracking().AnyAsync(t => t.KeyId == id && t.Status == StoreKeyTransferStatus.Pending, ct))
                {
                    throw ApiException.Conflict("Für diesen Schlüssel wartet schon eine Übergabe auf Bestätigung.");
                }

                var now = clock.GetUtcNow();
                var transfer = new StoreKeyTransferRecord
                {
                    KeyId = key.Id, StoreId = key.StoreId, FromId = me, ToId = to.EmployeeId, Status = StoreKeyTransferStatus.Pending, RequestedAt = now, RequestedBy = me,
                };
                db.StoreKeyTransfers.Add(transfer);
                notifier.Send(StoreKeyNotifier.Requested, transfer.Id, to.EmployeeId, transfer.Id);
                await SaveAsync(db, ct);
                return Answer.Created(new StoreKeyPendingDto(transfer.Id, to.EmployeeId, to.Name, now));
            })
            .RequireAuthorization(own);

        // Only the recipient confirms or declines; only the holder who handed over takes it back. Anybody else is not told that the handover exists (404).
        app.MapPost("/api/store-keys/transfers/{id:guid}/accept", async (Guid id, ClaimsPrincipal user, PortalDbContext db, StoreKeyNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var transfer = await db.StoreKeyTransfers.FirstOrDefaultAsync(t => t.Id == id && t.ToId == me, ct) ?? throw ApiException.NotFound();
                EnsurePending(transfer);
                var key = await db.StoreKeys.FirstAsync(k => k.Id == transfer.KeyId, ct);
                if (!key.IsActive || key.HolderId != transfer.FromId)
                {
                    throw ApiException.Conflict("Diese Übergabe ist nicht mehr gültig.");
                }

                var now = clock.GetUtcNow();
                transfer.Status = StoreKeyTransferStatus.Accepted;
                transfer.RespondedAt = now;
                transfer.RespondedBy = me;
                key.HolderId = me;
                key.HolderSince = now;
                if (transfer.FromId is { } from)
                {
                    notifier.Send(StoreKeyNotifier.Decided, transfer.Id, from, transfer.Id);
                }

                await SaveAsync(db, ct);
                return Answer.Ok(new StoreKeyTransferStatusDto(transfer.Id, transfer.Status.ToString()));
            })
            .RequireAuthorization(own);

        app.MapPost("/api/store-keys/transfers/{id:guid}/decline", async (Guid id, ClaimsPrincipal user, PortalDbContext db, StoreKeyNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var transfer = await db.StoreKeyTransfers.FirstOrDefaultAsync(t => t.Id == id && t.ToId == me, ct) ?? throw ApiException.NotFound();
                EnsurePending(transfer);
                transfer.Status = StoreKeyTransferStatus.Declined;
                transfer.RespondedAt = clock.GetUtcNow();
                transfer.RespondedBy = me;
                if (transfer.FromId is { } from)
                {
                    notifier.Send(StoreKeyNotifier.Decided, transfer.Id, from, transfer.Id);
                }

                await SaveAsync(db, ct);
                return Answer.Ok(new StoreKeyTransferStatusDto(transfer.Id, transfer.Status.ToString()));
            })
            .RequireAuthorization(own);

        app.MapPost("/api/store-keys/transfers/{id:guid}/cancel", async (Guid id, ClaimsPrincipal user, PortalDbContext db, StoreKeyNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var transfer = await db.StoreKeyTransfers.FirstOrDefaultAsync(t => t.Id == id && t.FromId == me && t.RequestedBy == me, ct) ?? throw ApiException.NotFound();
                EnsurePending(transfer);
                transfer.Status = StoreKeyTransferStatus.Cancelled;
                transfer.RespondedAt = clock.GetUtcNow();
                transfer.RespondedBy = me;
                notifier.Send(StoreKeyNotifier.Withdrawn, transfer.Id, transfer.ToId, transfer.Id);
                await SaveAsync(db, ct);
                return Answer.Ok(new StoreKeyTransferStatusDto(transfer.Id, transfer.Status.ToString()));
            })
            .RequireAuthorization(own);

        return app;
    }

    /// <summary>The keys of the stores in the list of the administration (<c>GET /api/store-registers</c>), with their holders.</summary>
    internal static async Task<IReadOnlyList<StoreKeyDto>> ForStoresAsync(PortalDbContext db, IReadOnlyCollection<Guid> storeIds, Guid? onlyStore, PortalCalendar calendar, CancellationToken ct)
    {
        var ids = storeIds.ToArray();
        var query = db.StoreKeys.AsNoTracking().Where(k => ids.Contains(k.StoreId));
        if (onlyStore is { } only)
        {
            query = query.Where(k => k.StoreId == only);
        }

        return await ToDtosAsync(db, await query.ToListAsync(ct), calendar, ct);
    }

    public sealed record StoreKeyTransferStatusDto(Guid Id, string Status);

    private static void EnsurePending(StoreKeyTransferRecord transfer)
    {
        if (transfer.Status != StoreKeyTransferStatus.Pending)
        {
            throw ApiException.Conflict("Diese Übergabe ist schon beantwortet oder zurückgenommen.");
        }
    }

    private static void EnsureManageReach(PrivilegeReach? reach, Guid storeId, string action)
    {
        if (reach is null || (!reach.Unrestricted && !reach.StoreIds.Contains(storeId)))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message(action));
        }
    }

    /// <summary>The person must be in the copy of the employees and must not have left (422 on the field).</summary>
    private static async Task<Portal.Infrastructure.Messaging.PersonRecord> EnsurePersonAsync(PortalDbContext db, Guid employeeId, string field, PortalCalendar calendar, CancellationToken ct)
    {
        var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == employeeId, ct) ?? throw ApiException.Validation(field, "Diese Person ist nicht bekannt.");
        return person.ExitDate is { } exit && exit < calendar.Today ? throw ApiException.Validation(field, "Diese Person ist schon ausgeschieden.") : person;
    }

    /// <summary>Sets the holder and records it as an assignment of the administration (first holder, correction).</summary>
    private static void Assign(PortalDbContext db, StoreKeyRecord key, Guid to, DateTimeOffset at, Guid by)
    {
        db.StoreKeyTransfers.Add(new StoreKeyTransferRecord
        {
            KeyId = key.Id, StoreId = key.StoreId, FromId = key.HolderId, ToId = to, Status = StoreKeyTransferStatus.Assigned, RequestedAt = at, RequestedBy = by, RespondedAt = at, RespondedBy = by,
        });
        key.HolderId = to;
        key.HolderSince = at;
    }

    /// <summary>An open handover of the key becomes void (the key was assigned or deactivated); the recipient is told.</summary>
    private static async Task WithdrawPendingAsync(PortalDbContext db, StoreKeyNotifier notifier, Guid keyId, DateTimeOffset now, Guid by, CancellationToken ct)
    {
        var pending = await db.StoreKeyTransfers.FirstOrDefaultAsync(t => t.KeyId == keyId && t.Status == StoreKeyTransferStatus.Pending, ct);
        if (pending is null)
        {
            return;
        }

        pending.Status = StoreKeyTransferStatus.Cancelled;
        pending.RespondedAt = now;
        pending.RespondedBy = by;
        notifier.Send(StoreKeyNotifier.Withdrawn, pending.Id, pending.ToId, pending.Id);
    }

    private static async Task EnsureUniqueAsync(PortalDbContext db, Guid storeId, string name, Guid? except, CancellationToken ct)
    {
        var names = await db.StoreKeys.AsNoTracking().Where(k => k.StoreId == storeId && k.Id != except).Select(k => k.Name).ToListAsync(ct);
        if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("In dieser Filiale gibt es schon einen Schlüssel mit diesem Namen.");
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
            // the name is unique per store and a key has one open handover: two requests that met
            throw ApiException.Conflict("Das ging gerade schon ein anderer Vorgang durch. Bitte die Seite neu laden und noch einmal versuchen.");
        }
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(PortalDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Where(i => i != Guid.Empty).Distinct().ToList();
        return await db.People.AsNoTracking().Where(p => wanted.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
    }

    private static async Task<Dictionary<Guid, Portal.Infrastructure.Messaging.StoreRecord>> StoresAsync(PortalDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        return await db.Stores.AsNoTracking().Where(s => wanted.Contains(s.StoreId)).ToDictionaryAsync(s => s.StoreId, ct);
    }

    private static async Task<IReadOnlyList<StoreKeyDto>> ToDtosAsync(PortalDbContext db, IReadOnlyCollection<StoreKeyRecord> keys, PortalCalendar calendar, CancellationToken ct)
    {
        var keyIds = keys.Select(k => k.Id).ToList();
        var pending = await db.StoreKeyTransfers.AsNoTracking().Where(t => keyIds.Contains(t.KeyId) && t.Status == StoreKeyTransferStatus.Pending).ToDictionaryAsync(t => t.KeyId, ct);
        var holderIds = keys.Where(k => k.HolderId is not null).Select(k => k.HolderId!.Value).Concat(pending.Values.Select(p => p.ToId)).Distinct().ToList();
        var people = await db.People.AsNoTracking().Where(p => holderIds.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, ct);
        var stores = await StoresAsync(db, keys.Select(k => k.StoreId), ct);
        var today = calendar.Today;

        return [.. keys
            .OrderBy(k => stores[k.StoreId].StoreNumber, StringComparer.Ordinal)
            .ThenBy(k => k.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(k =>
            {
                var store = stores[k.StoreId];
                StoreKeyPersonDto? holder = k.HolderId is { } h && people.TryGetValue(h, out var person)
                    ? new StoreKeyPersonDto(h, person.Name, person.ExitDate is { } exit && exit < today)
                    : null;
                StoreKeyPendingDto? waiting = pending.TryGetValue(k.Id, out var p)
                    ? new StoreKeyPendingDto(p.Id, p.ToId, people.TryGetValue(p.ToId, out var to) ? to.Name : null, p.RequestedAt)
                    : null;
                return new StoreKeyDto(k.Id, k.StoreId, store.StoreNumber, store.Name, k.Name, k.IsActive, holder, k.HolderSince, waiting);
            })];
    }
}
