using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Core.Faqs;
using Portal.Infrastructure;
using Portal.Infrastructure.CashRegisters;
using Portal.Infrastructure.Logbook;
using Shared.Authorization;

namespace Portal.Api.CashRegisters;

/// <summary>
/// A cash register or the key box of a store (<c>Kind</c>: <c>register</c> or <c>keybox</c>, decision 66). <c>SealedBy</c> is the initials of the person who
/// last recorded it; <c>SealAttachedBy</c> (initials) and <c>SealPhotoId</c> belong to the current seal (from its form), <c>StateChangedAt</c> is when the state
/// was set (taken by the service).
/// </summary>
public sealed record CashRegisterDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, string Name, string Kind, bool Sealed, DateTimeOffset StateChangedAt,
    DateTimeOffset LastRecordedAt, string RecordedBy, string? RecordedByName, Guid? SealPhotoId, string? SealAttachedBy, string? SealAttachedByName);

public sealed record CashRegisterStoreDto(Guid Id, string Number, string Name);

public sealed record CashRegisterSummaryDto(int Stores, int Registers, int Sealed, int NotSealed);

/// <summary>A store in the statistic: its registers, how many are sealed and since when the oldest register without a seal has been without one.</summary>
public sealed record CashRegisterStoreStatisticDto(Guid StoreId, string StoreNumber, string StoreName, int Registers, int Sealed, int NotSealed, DateTimeOffset? NotSealedSince);

/// <summary>How often a seal was set (<c>Sealed</c>, renewed ones included) and lifted in a month (<c>yyyy-MM</c>, UTC).</summary>
public sealed record CashRegisterMonthStatisticDto(string Month, int Sealed, int Unsealed);

public sealed record CashRegisterStatisticsDto(CashRegisterSummaryDto Summary, IReadOnlyList<CashRegisterStoreStatisticDto> Stores, IReadOnlyList<CashRegisterMonthStatisticDto> Months);

public sealed record CashRegisterListDto(CashRegisterSummaryDto Summary, IReadOnlyList<CashRegisterStoreDto> Stores, IReadOnlyList<CashRegisterDto> Items);

public sealed record CashRegisterEventDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, Guid RegisterId, string RegisterName, string Kind, DateTimeOffset At, string By, string? ByName,
    Guid? PhotoId, string? AttachedBy, string? AttachedByName);

/// <summary>
/// The form of a seal: the photo (uploaded first, its id) and who attached the seal (the id of an employee). The date and time are taken by the service.
/// </summary>
public sealed record SealFormRequest(Guid? PhotoId, Guid? SealedBy);

public sealed record CashRegisterPhotoDto(Guid Id);

public sealed record CashRegisterPersonDto(Guid Id, string Name);

/// <summary><c>Time</c> is the local time of day as <c>HH:mm</c>.</summary>
public sealed record CashRegisterReminderSettingsDto(bool Enabled, string Time);

public sealed record SaveCashRegisterReminderSettingsRequest(bool? Enabled, string? Time);

/// <summary>
/// The Kassenregister (Filialbetrieb): the seals of the cash registers and the key box of the stores. <b>Which registers a store has is master data</b> kept
/// under "Verwalten" (<c>/api/store-registers</c>, decision 66); here they are only sealed, unsealed and looked at. Reading and recording (seal) are two
/// privileges, each scopable by store. The seal is a plain state that is set explicitly. <b>Setting a seal is a form</b>: a photo of the seal and who
/// attached it are required, the date and time are taken by the service; lifting it ("Siegel aufheben") needs nothing; a new entry starts not sealed.
/// Deactivated entries are not listed, sealed or counted. The history of a store keeps every step (with the photo and the person of a seal).
/// Organisation data (class 1); the person is shown by initials and name. TODO(Entscheidung): how long the photos are kept (they can show people).
/// </summary>
public static class CashRegisterEndpoints
{
    private const int MaxHistory = 500;
    private const int MaxPeople = 20;

    public static WebApplication MapCashRegisterEndpoints(this WebApplication app)
    {
        var record = AppPolicies.Privilege(PortalPrivileges.CashRegisterRecord);

        app.MapGet("/api/cash-registers", async (Guid? storeId, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, CancellationToken ct) =>
            {
                var stores = await StoresInReachAsync(await ReadReachAsync(user, access, structures, ct), db, ct);
                var ids = stores.Select(s => s.StoreId).ToList();
                var registers = await db.CashRegisters.AsNoTracking().Where(r => r.IsActive && ids.Contains(r.StoreId)).ToListAsync(ct);
                var summary =new CashRegisterSummaryDto(stores.Count, registers.Count, registers.Count(r => r.IsSealed), registers.Count(r => !r.IsSealed));
                var shown = (storeId is { } only ? registers.Where(r => r.StoreId == only) : registers).ToList();
                var names = await NamesAsync(db, shown.SelectMany(r => new[] { r.LastRecordedBy, r.SealAttachedBy ?? Guid.Empty }), ct);
                var byStore = stores.ToDictionary(s => s.StoreId);
                return Answer.Ok(new CashRegisterListDto(
                    summary,
                    [.. stores.Select(s => new CashRegisterStoreDto(s.StoreId, s.StoreNumber, s.Name))],
                    [.. shown.OrderBy(r => byStore[r.StoreId].StoreNumber, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => ToDto(r, byStore[r.StoreId], names))]));
            })
            .RequireAuthorization();

        // The statistic (Statistik > Kassenregister): per store the registers with and without a seal, and the seals set and lifted per month (the last twelve months).
        app.MapGet("/api/cash-registers/statistics", async (ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var scope = await ReadReachAsync(user, access, structures, ct, PortalPrivileges.CashRegisterReadStatistics);
                var stores = await StoresInReachAsync(scope, db, ct);
                var ids = stores.Select(s => s.StoreId).ToList();
                var registers = await db.CashRegisters.AsNoTracking().Where(r => r.IsActive && ids.Contains(r.StoreId)).ToListAsync(ct);
                var from =new DateTimeOffset(clock.GetUtcNow().Year, clock.GetUtcNow().Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(-11);
                var events = await db.CashRegisterEvents.AsNoTracking()
                    .Where(e => ids.Contains(e.StoreId) && e.At >= from && (e.Kind == CashRegisterEventKind.Sealed || e.Kind == CashRegisterEventKind.Unsealed))
                    .Select(e => new { e.At, e.Kind })
                    .ToListAsync(ct);

                var byStore = registers.GroupBy(r => r.StoreId).ToDictionary(g => g.Key);
                var rows = stores.Where(s => byStore.ContainsKey(s.StoreId)).Select(s =>
                {
                    var own = byStore[s.StoreId].ToList();
                    var open = own.Where(r => !r.IsSealed).ToList();
                    return new CashRegisterStoreStatisticDto(s.StoreId, s.StoreNumber, s.Name, own.Count, own.Count - open.Count, open.Count, open.Count == 0 ? null : open.Min(r => r.StateChangedAt));
                }).ToList();
                var months = Enumerable.Range(0, 12).Select(i => from.AddMonths(i)).Select(m => new CashRegisterMonthStatisticDto(
                    m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                    events.Count(e => e.Kind == CashRegisterEventKind.Sealed && e.At.Year == m.Year && e.At.Month == m.Month),
                    events.Count(e => e.Kind == CashRegisterEventKind.Unsealed && e.At.Year == m.Year && e.At.Month == m.Month))).ToList();
                return Answer.Ok(new CashRegisterStatisticsDto(
                    new CashRegisterSummaryDto(stores.Count, registers.Count, registers.Count(r => r.IsSealed), registers.Count(r => !r.IsSealed)), rows, months));
            })
            .RequireAuthorization();

        // "Siegel anbringen / erneuern": the form of a seal (photo and who attached it); the date and time are taken here.
        app.MapPost("/api/cash-registers/{id:guid}/seal", async (Guid id, SealFormRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await FindAsync(db, id, access.ReachOf(user, PortalPrivileges.CashRegisterRecord), "update", ct);
                var now = clock.GetUtcNow();
                var me = user.EmployeeIdOrEmpty();
                var form = await TakeFormAsync(db, request.PhotoId, request.SealedBy, me, now, ct);
                row.SetSealed(true, now, me, form.PhotoId, form.SealedBy); // also when it is sealed already: a renewed seal is a step of its own
                db.CashRegisterEvents.Add(Event(row, CashRegisterEventKind.Sealed, now, me, form));
                await db.SaveChangesAsync(ct);
                var store = await db.Stores.AsNoTracking().SingleAsync(s => s.StoreId == row.StoreId, ct);
                return Answer.Ok(ToDto(row, store, await NamesAsync(db, [row.LastRecordedBy, row.SealAttachedBy ?? Guid.Empty], ct)));
            })
            .RequireAuthorization(record);

        // "Siegel aufheben": the drawer is not sealed any more. Without a seal there is nothing to do (no history line).
        app.MapPost("/api/cash-registers/{id:guid}/unseal", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await FindAsync(db, id, access.ReachOf(user, PortalPrivileges.CashRegisterRecord), "update", ct);
                if (row.IsSealed)
                {
                    var now = clock.GetUtcNow();
                    row.SetSealed(false, now, user.EmployeeIdOrEmpty());
                    db.CashRegisterEvents.Add(Event(row, CashRegisterEventKind.Unsealed, now, user.EmployeeIdOrEmpty()));
                    await db.SaveChangesAsync(ct);
                }

                var store = await db.Stores.AsNoTracking().SingleAsync(s => s.StoreId == row.StoreId, ct);
                return Answer.Ok(ToDto(row, store, await NamesAsync(db, [row.LastRecordedBy, row.SealAttachedBy ?? Guid.Empty], ct)));
            })
            .RequireAuthorization(record);

        // The history of one store or of all stores in reach, newest first.
        app.MapGet("/api/cash-registers/history", async (Guid? storeId, int? take, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, CancellationToken ct) =>
            {
                var scope = await ReadReachAsync(user, access, structures, ct);
                if (storeId is { } one && (!scope.Unrestricted && !scope.StoreIds.Contains(one)))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var stores = (await StoresInReachAsync(scope, db, ct, includeClosed: true)).ToDictionary(s => s.StoreId);
                var query = db.CashRegisterEvents.AsNoTracking().Where(e => stores.Keys.Contains(e.StoreId));
                if (storeId is { } only)
                {
                    query = query.Where(e => e.StoreId == only);
                }

                var events = await query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(Math.Clamp(take ?? 100, 1, MaxHistory)).ToListAsync(ct);
                var names = await NamesAsync(db, events.SelectMany(e => new[] { e.By, e.AttachedBy ?? Guid.Empty }), ct);
                return Answer.Ok(events.Select(e => new CashRegisterEventDto(
                    e.Id, e.StoreId, stores[e.StoreId].StoreNumber, stores[e.StoreId].Name, e.RegisterId, e.RegisterName, e.Kind.ToString().ToLowerInvariant(),
                    e.At, CashRegisterInitials.Of(names.GetValueOrDefault(e.By)), names.GetValueOrDefault(e.By),
                    e.PhotoId, e.AttachedBy is { } by ? CashRegisterInitials.Of(names.GetValueOrDefault(by)) : null, e.AttachedBy is { } by2 ? names.GetValueOrDefault(by2) : null)));
            })
            .RequireAuthorization();

        MapPhotos(app, record);

        // The people to choose from in the form of a seal ("who attached the seal"): name search in the copy of the employees.
        app.MapGet("/api/cash-registers/people", async (string? query, PortalDbContext db, CancellationToken ct) =>
            {
                var text = (query ?? string.Empty).Trim();
                if (text.Length < 2)
                {
                    return Answer.Ok(Array.Empty<CashRegisterPersonDto>());
                }

                var pattern = "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
                var people = await db.People.AsNoTracking().Where(p => EF.Functions.ILike(p.Name, pattern, "\\")).OrderBy(p => p.Name).Take(MaxPeople).ToListAsync(ct);
                return Answer.Ok(people.Select(p => new CashRegisterPersonDto(p.EmployeeId, p.Name)));
            })
            .RequireAuthorization(record);

        // The daily reminder for registers that are not sealed: on or off and the local time of day.
        var manage = AppPolicies.Privilege(PortalPrivileges.CashRegisterManageReminders);
        app.MapGet("/api/cash-registers/reminder-settings", async (CashRegisterReminderService service, CancellationToken ct) =>
                Answer.Ok(ToDto(await service.GetSettingsAsync(ct))))
            .RequireAuthorization(manage);

        app.MapPut("/api/cash-registers/reminder-settings", async (SaveCashRegisterReminderSettingsRequest request, ClaimsPrincipal user, CashRegisterReminderService service, CancellationToken ct) =>
            {
                var validator = new Validator();
                if (request.Enabled is null)
                {
                    validator.Add("enabled", Validator.Required);
                }

                if (!TimeOnly.TryParseExact(request.Time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time))
                {
                    validator.Add("time", "Bitte eine Uhrzeit im Format HH:mm angeben, z. B. 18:00.");
                }

                validator.ThrowIfInvalid();
                return Answer.Ok(ToDto(await service.SaveSettingsAsync(new CashRegisterReminderSettings(request.Enabled!.Value, time), user.EmployeeIdOrEmpty(), ct)));
            })
            .RequireAuthorization(manage);

        return app;
    }

    /// <summary>
    /// The photo of a seal is uploaded first (a person who may record registers), then named in the form. Looking at it follows the reach of the register
    /// it belongs to (like the history); until a seal uses it only the person who uploaded it can see it.
    /// </summary>
    private static void MapPhotos(WebApplication app, string record)
    {
        app.MapPost("/api/cash-registers/photos", async (HttpRequest request, ClaimsPrincipal user, PortalDbContext db, ICashRegisterPhotoStorage storage, TimeProvider clock, CancellationToken ct) =>
            {
                if (!request.HasFormContentType || (await request.ReadFormAsync(ct)).Files.GetFile("file") is not { } file)
                {
                    throw ApiException.BadRequest("Es wurde keine Datei übermittelt.");
                }

                if (file.Length > FaqImageFormat.MaxBytes)
                {
                    throw ApiException.Validation("file", "Die Datei ist zu groß. Erlaubt sind höchstens 5 MB.");
                }

                await using var stream = file.OpenReadStream();
                var header = new byte[FaqImageFormat.HeaderLength];
                var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
                var extension = FaqImageFormat.DetectExtension(header.AsSpan(0, read))
                    ?? throw ApiException.Validation("file", "Nur PNG-, JPEG- oder WebP-Bilder sind erlaubt.");
                stream.Position = 0;

                var photo = new CashRegisterPhotoRecord { Extension = extension, UploadedBy = user.EmployeeIdOrEmpty(), UploadedAt = clock.GetUtcNow() };
                await storage.SaveAsync(photo.Id, extension, stream, ct);
                db.CashRegisterPhotos.Add(photo);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new CashRegisterPhotoDto(photo.Id));
            })
            .RequireAuthorization(record);

        app.MapGet("/api/cash-registers/photos/{id:guid}", async (Guid id, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, ICashRegisterPhotoStorage storage, HttpContext http, CancellationToken ct) =>
            {
                var photo = await db.CashRegisterPhotos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw ApiException.NotFound();
                var storeId = await db.CashRegisterEvents.AsNoTracking().Where(e => e.PhotoId == id).Select(e => (Guid?)e.StoreId).FirstOrDefaultAsync(ct);
                if (storeId is { } store)
                {
                    var reach = await ReadReachAsync(user, access, structures, ct);
                    if (!reach.Unrestricted && !reach.StoreIds.Contains(store))
                    {
                        throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                    }
                }
                else if (photo.UploadedBy != user.EmployeeIdOrEmpty())
                {
                    throw ApiException.NotFound(); // not used yet: private to who uploaded it
                }

                var stream = storage.Open(photo.Id, photo.Extension) ?? throw ApiException.NotFound();
                http.Response.HardenPrivate();
                return Results.Stream(stream, FaqImageFormat.ContentType(photo.Extension));
            })
            .RequireAuthorization();
    }

    private static CashRegisterReminderSettingsDto ToDto(CashRegisterReminderSettings s) => new(s.Enabled, s.Time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Who may look and where: the stores of the privilege plus <b>always every store of the districts a person leads</b> (the hierarchy of the Berichtsheft),
    /// even without the privilege. Nobody with neither gets 403.
    /// </summary>
    private static async Task<PrivilegeReach> ReadReachAsync(ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, CancellationToken ct, string privilege = PortalPrivileges.CashRegisterRead)
    {
        var own = access.ReachOf(user, privilege);
        if (own is { Unrestricted: true })
        {
            return own;
        }

        var district = CashRegisterReach.DistrictStores(await structures.LoadAsync(ct), user.EmployeeIdOrEmpty());
        if (own is null && district.Count == 0)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
        }

        return PrivilegeReach.Stores((own?.StoreIds ?? new HashSet<Guid>()).Concat(district), own?.EmployeeIds ?? new HashSet<Guid>());
    }

    /// <summary>What a seal needs from its form, checked: the photo (uploaded by this person, not used yet) and the person who attached the seal (known).</summary>
    private readonly record struct SealForm(Guid PhotoId, Guid SealedBy);

    private static async Task<SealForm> TakeFormAsync(PortalDbContext db, Guid? photoId, Guid? sealedBy, Guid me, DateTimeOffset now, CancellationToken ct)
    {
        var validator = new Validator();
        if (photoId is null)
        {
            validator.Add("photoId", "Bitte ein Foto des Siegels hochladen.");
        }

        if (sealedBy is null)
        {
            validator.Add("sealedBy", "Bitte angeben, wer das Siegel angebracht hat.");
        }

        validator.ThrowIfInvalid();

        var photo = await db.CashRegisterPhotos.FirstOrDefaultAsync(p => p.Id == photoId!.Value, ct);
        if (photo is null || photo.UploadedBy != me || photo.UsedAt is not null)
        {
            throw ApiException.Validation("photoId", "Das Foto ist unbekannt oder wurde schon verwendet. Bitte noch einmal hochladen.");
        }

        if (!await db.People.AnyAsync(p => p.EmployeeId == sealedBy!.Value, ct))
        {
            throw ApiException.Validation("sealedBy", "Diese Person ist unbekannt.");
        }

        photo.UsedAt = now;
        return new SealForm(photo.Id, sealedBy!.Value);
    }

    private static CashRegisterEventRecord Event(CashRegisterRecord row, CashRegisterEventKind kind, DateTimeOffset at, Guid by, SealForm? form = null) =>
        new() { StoreId = row.StoreId, RegisterId = row.Id, RegisterName = row.Name, Kind = kind, At = at, By = by, PhotoId = form?.PhotoId, AttachedBy = form?.SealedBy };

    private static CashRegisterDto ToDto(CashRegisterRecord r, Portal.Infrastructure.Messaging.StoreRecord store, IReadOnlyDictionary<Guid, string> names) => new(
        r.Id, r.StoreId, store.StoreNumber, store.Name, r.Name, CashRegisterKinds.Key(r.Kind), r.IsSealed, r.StateChangedAt, r.LastRecordedAt,
        CashRegisterInitials.Of(names.GetValueOrDefault(r.LastRecordedBy)), names.GetValueOrDefault(r.LastRecordedBy),
        r.SealPhotoId,
        r.SealAttachedBy is { } by ? CashRegisterInitials.Of(names.GetValueOrDefault(by)) : null,
        r.SealAttachedBy is { } by2 ? names.GetValueOrDefault(by2) : null);

    private static async Task<Dictionary<Guid, string>> NamesAsync(PortalDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var distinct = ids.Where(id => id != Guid.Empty).Distinct().ToList();
        return await db.People.AsNoTracking().Where(p => distinct.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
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

    /// <summary>The register, if its store is in reach; otherwise 403 (exists) or 404.</summary>
    private static async Task<CashRegisterRecord> FindAsync(PortalDbContext db, Guid id, PrivilegeReach? reach, string verb, CancellationToken ct)
    {
        var row = await db.CashRegisters.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw ApiException.NotFound();
        if (reach is null || (!reach.Unrestricted && !reach.StoreIds.Contains(row.StoreId)))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message(verb));
        }

        return row.IsActive ? row : throw ApiException.Conflict("Diese Kasse ist deaktiviert.");
    }
}
