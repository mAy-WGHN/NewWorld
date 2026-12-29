using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.ChangeCounts;
using Portal.Core.Faqs;
using Portal.Core.Logbook;
using Portal.Core.StoreChecks;
using Portal.Infrastructure;
using Portal.Infrastructure.StoreChecks;
using Shared.Authorization;

namespace Portal.Api.StoreChecks;

public sealed record StoreCheckStoreDto(Guid Id, string Number, string Name);

public sealed record StoreCheckFormDto(DateOnly Today, IReadOnlyList<StoreCheckStoreDto> Stores, IReadOnlyList<StoreCheckSection> Sections, IReadOnlyList<StoreCheckFigureKind> Figures);

/// <summary><c>Status</c>: <c>draft</c> or <c>completed</c>. <c>Rated</c>/<c>Total</c>: the points of the store type.</summary>
public sealed record StoreCheckListItemDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, StoreCheckType Type, DateOnly VisitDate, string Status, string? Auditor, int Rated, int Total, int Ok, int Warn, int Bad);

public sealed record StoreCheckPhotoDto(Guid Id, string ItemKey);

public sealed record StoreCheckDto(
    Guid Id, Guid StoreId, string StoreNumber, string StoreName, StoreCheckType Type, DateOnly VisitDate, string Status, string? Auditor, int Version, bool CanEdit,
    DateTimeOffset? CompletedAt, StoreCheckContent Content, IReadOnlyList<StoreCheckPhotoDto> Photos, IReadOnlyList<StoreCheckSection> Sections);

public sealed record CreateStoreCheckRequest(Guid? StoreId, string? Type, DateOnly? VisitDate);

public sealed record SaveStoreCheckRequest(int? Version, string? Type, DateOnly? VisitDate, StoreCheckContent? Content);

public sealed record CompleteStoreCheckRequest(int? Version);

public sealed record StoreCheckPhotoCreatedDto(Guid Id);

public sealed record StoreCheckTemplateDto(int Version, IReadOnlyList<StoreCheckSection> Sections, DateTimeOffset? ChangedAt, string? ChangedBy);

public sealed record SaveStoreCheckTemplateRequest(int? Version, IReadOnlyList<StoreCheckSectionInput>? Sections);

public sealed record StoreCheckStoreStatisticDto(Guid StoreId, string Number, string Name, int Checks, DateOnly? LastVisit, int? LastPercent, int? Percent, int Warn, int Bad,
    IReadOnlyList<StoreCheckFindingDto> Findings);

public sealed record StoreCheckFindingDto(DateOnly VisitDate, string Section, string Text);

public sealed record StoreCheckRateDto(string Key, string Title, int? Percent, int Warn, int Bad);

public sealed record StoreCheckPointStatisticDto(string Key, string Text, string Section, int Ok, int Warn, int Bad);

public sealed record StoreCheckMonthStatisticDto(string Month, int Checks, int? Percent);

/// <summary>Figures only: no free texts, no photos, no auditors.</summary>
public sealed record StoreCheckStatisticsDto(
    DateOnly From, DateOnly To, int Checks, int VisitedStores, int? Percent, int Warn, int Bad, IReadOnlyList<StoreCheckStoreStatisticDto> Stores,
    IReadOnlyList<StoreCheckRateDto> Sections, IReadOnlyList<StoreCheckPointStatisticDto> Points, IReadOnlyList<StoreCheckMonthStatisticDto> Months);

/// <summary>
/// The Filialcheck (decision 70): the visit of a store with its checklist. <c>storecheck:submit</c> (by store) creates, edits and completes own checks;
/// <c>storecheck:read</c> (by store) sees the completed ones of everybody. A draft is visible to its auditor only (anybody else: not found).
/// <c>storecheck:manage-template</c> maintains the points; <c>storecheck:read-statistics</c> (by store) sees figures of the completed checks.
/// Free texts and photos are class 2 and stay in the Portal.
/// </summary>
public static class StoreCheckEndpoints
{
    private const int MaxItems = 500;

    private static readonly JsonSerializerOptions ContentJson = new(JsonSerializerDefaults.Web);

    public static WebApplication MapStoreCheckEndpoints(this WebApplication app)
    {
        app.MapGet("/api/store-checks/form", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.StoreCheckSubmit);
                if (reach is null && access.ReachOf(user, PortalPrivileges.StoreCheckRead) is null)
                {
                    throw Forbidden("read");
                }

                var stores = db.Stores.AsNoTracking().Where(s => s.IsActive);
                if (reach is null)
                {
                    stores = stores.Where(_ => false);
                }
                else if (!reach.Unrestricted)
                {
                    var ids = reach.StoreIds.ToArray();
                    stores = stores.Where(s => ids.Contains(s.StoreId));
                }

                var list = await stores.OrderBy(s => s.StoreNumber).Select(s => new StoreCheckStoreDto(s.StoreId, s.StoreNumber, s.Name)).ToListAsync(ct);
                var template = await CurrentTemplateAsync(db, ct);
                return Answer.Ok(new StoreCheckFormDto(Today(options, clock), list, template.Sections, StoreCheckCatalog.Figures));
            })
            .RequireAuthorization();

        app.MapGet("/api/store-checks", async (Guid? storeId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var query = Visible(user, access, db) ?? throw Forbidden("read");
                if (storeId is { } one)
                {
                    query = query.Where(c => c.StoreId == one);
                }

                var checks = await query.AsNoTracking().OrderByDescending(c => c.VisitDate).ThenByDescending(c => c.CreatedAt).Take(MaxItems).ToListAsync(ct);
                var stores = await StoresAsync(db, checks.Select(c => c.StoreId), ct);
                var people = await PeopleAsync(db, checks.Select(c => c.AuditorId), ct);
                var templates = await TemplatesAsync(db, checks.Select(c => c.TemplateVersion), ct);
                return Answer.Ok(checks.Select(c =>
                {
                    var keys = StoreCheckCatalog.SectionsFor(templates[c.TemplateVersion], c.Type).SelectMany(s => s.Items).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
                    var answers = Read(c).Answers.Where(a => keys.Contains(a.Key)).Select(a => a.Value).ToList();
                    var store = stores.GetValueOrDefault(c.StoreId);
                    return new StoreCheckListItemDto(
                        c.Id, c.StoreId, store?.Number ?? "", store?.Name ?? "", c.Type, c.VisitDate, Status(c), people.GetValueOrDefault(c.AuditorId),
                        answers.Count, keys.Count, answers.Count(a => a == "ok"), answers.Count(a => a == "warn"), answers.Count(a => a == "bad"));
                }).ToList());
            })
            .RequireAuthorization();

        app.MapPost("/api/store-checks", async (CreateStoreCheckRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var type = StoreCheckRules.ParseType(request.Type);
                var validator = new Validator();
                if (request.StoreId is null)
                {
                    validator.Add("storeId", Validator.Required);
                }

                CheckTypeAndDate(validator, type, request.VisitDate, Today(options, clock));
                var reach = access.ReachOf(user, PortalPrivileges.StoreCheckSubmit) ?? throw Forbidden("create");
                validator.ThrowIfInvalid();

                var storeId = request.StoreId!.Value;
                if (!reach.Unrestricted && !reach.StoreIds.Contains(storeId))
                {
                    throw Forbidden("create");
                }

                if (!await db.Stores.AnyAsync(s => s.StoreId == storeId && s.IsActive, ct))
                {
                    throw ApiException.Validation("storeId", "Diese Filiale gibt es nicht oder sie ist geschlossen.");
                }

                var template = await CurrentTemplateAsync(db, ct);
                var check = new StoreCheckRecord { StoreId = storeId, TemplateVersion = template.Version, Type = type, VisitDate = request.VisitDate!.Value, AuditorId = Me(user), CreatedAt = clock.GetUtcNow() };
                db.StoreChecks.Add(check);
                await db.SaveChangesAsync(ct);
                return Answer.Created(await ToDtoAsync(check, user, access, db, ct));
            })
            .RequireAuthorization();

        app.MapGet("/api/store-checks/{id:guid}", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(await ToDtoAsync(await FindAsync(id, user, access, db, ct), user, access, db, ct)))
            .RequireAuthorization();

        app.MapPut("/api/store-checks/{id:guid}", async (Guid id, SaveStoreCheckRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var check = await FindDraftAsync(id, user, access, db, ct);
                EnsureVersion(check, request.Version);
                var type = StoreCheckRules.ParseType(request.Type);
                var validator = new Validator();
                CheckTypeAndDate(validator, type, request.VisitDate, Today(options, clock));
                var template = (await TemplatesAsync(db, [check.TemplateVersion], ct))[check.TemplateVersion];
                foreach (var problem in request.Content is null ? [new("content", Validator.Required)] : StoreCheckRules.Validate(request.Content, template))
                {
                    validator.Add(problem.Field, problem.Message);
                }

                validator.ThrowIfInvalid();
                check.Type = type;
                check.VisitDate = request.VisitDate!.Value;
                check.ContentJson = JsonSerializer.Serialize(request.Content, ContentJson);
                check.Version++;
                await SaveAsync(db, ct);
                return Answer.Ok(await ToDtoAsync(check, user, access, db, ct));
            })
            .RequireAuthorization();

        app.MapPost("/api/store-checks/{id:guid}/complete", async (Guid id, CompleteStoreCheckRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var check = await FindDraftAsync(id, user, access, db, ct);
                EnsureVersion(check, request.Version);
                check.CompletedAt = clock.GetUtcNow();
                check.Version++;
                await SaveAsync(db, ct);
                return Answer.Ok(await ToDtoAsync(check, user, access, db, ct));
            })
            .RequireAuthorization();

        app.MapDelete("/api/store-checks/{id:guid}", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, IStoreCheckPhotoStorage storage, CancellationToken ct) =>
            {
                var check = await FindDraftAsync(id, user, access, db, ct);
                var photos = await db.StoreCheckPhotos.Where(p => p.CheckId == id).ToListAsync(ct);
                db.StoreCheckPhotos.RemoveRange(photos);
                db.StoreChecks.Remove(check);
                await db.SaveChangesAsync(ct);
                foreach (var photo in photos)
                {
                    storage.Delete(photo.Id, photo.Extension);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization();

        MapTemplate(app);
        MapStatistics(app);
        MapPhotos(app);
        return app;
    }

    private static void MapTemplate(WebApplication app)
    {
        app.MapGet("/api/store-checks/template", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                _ = access.ReachOf(user, PortalPrivileges.StoreCheckManageTemplate) ?? throw Forbidden("read");
                var template = await CurrentTemplateAsync(db, ct);
                var person = template.CreatedBy is { } by ? (await PeopleAsync(db, [by], ct)).GetValueOrDefault(by) : null;
                return Answer.Ok(new StoreCheckTemplateDto(template.Version, template.Sections, template.CreatedAt, person));
            })
            .RequireAuthorization();

        app.MapPut("/api/store-checks/template", async (SaveStoreCheckTemplateRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                _ = access.ReachOf(user, PortalPrivileges.StoreCheckManageTemplate) ?? throw Forbidden("update");
                var current = await CurrentTemplateAsync(db, ct);
                if (request.Version != current.Version)
                {
                    throw TemplateChanged();
                }

                var (sections, problems) = StoreCheckTemplate.Build(current.Sections, request.Sections);
                var validator = new Validator();
                foreach (var problem in problems)
                {
                    validator.Add(problem.Field, problem.Message);
                }

                validator.ThrowIfInvalid();
                var record = new StoreCheckTemplateRecord { Version = current.Version + 1, SectionsJson = JsonSerializer.Serialize(sections, ContentJson), CreatedAt = clock.GetUtcNow(), CreatedBy = Me(user) };
                db.StoreCheckTemplates.Add(record);
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // somebody saved the same version in the meantime
                    throw TemplateChanged();
                }

                var person = (await PeopleAsync(db, [record.CreatedBy], ct)).GetValueOrDefault(record.CreatedBy);
                return Answer.Ok(new StoreCheckTemplateDto(record.Version, sections, record.CreatedAt, person));
            })
            .RequireAuthorization();
    }

    private static void MapStatistics(WebApplication app)
    {
        app.MapGet("/api/store-checks/statistics", async (DateOnly? from, DateOnly? to, Guid? storeId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, LogbookOptions options, TimeProvider clock, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.StoreCheckReadStatistics) ?? throw Forbidden("read");
                if (storeId is { } one && !reach.Unrestricted && !reach.StoreIds.Contains(one))
                {
                    throw Forbidden("read");
                }

                var (since, until) = StoreCheckStatistics.Range(from, to, Today(options, clock));
                if (since > until)
                {
                    throw ApiException.Validation("from", "Der Zeitraum beginnt nach seinem Ende.");
                }

                var stores = db.Stores.AsNoTracking().AsQueryable();
                if (!reach.Unrestricted)
                {
                    var ids = reach.StoreIds.ToArray();
                    stores = stores.Where(s => ids.Contains(s.StoreId));
                }

                if (storeId is { } chosen)
                {
                    stores = stores.Where(s => s.StoreId == chosen);
                }

                var inReach = await stores.OrderBy(s => s.StoreNumber).Select(s => new { s.StoreId, s.StoreNumber, s.Name, s.IsActive }).ToListAsync(ct);
                var storeIds = inReach.Select(s => s.StoreId).ToArray();
                var checks = await db.StoreChecks.AsNoTracking()
                    .Where(c => c.CompletedAt != null && c.VisitDate >= since && c.VisitDate <= until && storeIds.Contains(c.StoreId))
                    .ToListAsync(ct);
                var facts = checks.Select(c => new StoreCheckFact(c.StoreId, c.VisitDate, Read(c).Answers)).ToList();

                // closed stores only appear if they were visited in the range
                var listed = inReach.Where(s => s.IsActive || checks.Any(c => c.StoreId == s.StoreId)).ToDictionary(s => s.StoreId);
                var summary = StoreCheckStatistics.Summarise(facts, [.. listed.Keys], await EveryPointAsync(db, ct));
                var total = summary.Total;

                return Answer.Ok(new StoreCheckStatisticsDto(
                    since, until, facts.Count, facts.Select(f => f.StoreId).Distinct().Count(), Percent(total), total.Warn, total.Bad,
                    [.. summary.Stores.Select(s => new StoreCheckStoreStatisticDto(
                        s.StoreId, listed[s.StoreId].StoreNumber, listed[s.StoreId].Name, s.Checks, s.LastVisit, Percent(s.Last), Percent(s.Counts), s.Counts.Warn, s.Counts.Bad,
                        [.. summary.Findings.Where(f => f.StoreId == s.StoreId).Select(f => new StoreCheckFindingDto(f.VisitDate, f.Section, f.Text))]))],
                    [.. summary.Sections.Select(s => new StoreCheckRateDto(s.Key, s.Title, Percent(s.Counts), s.Counts.Warn, s.Counts.Bad))],
                    [.. summary.Points.Select(p => new StoreCheckPointStatisticDto(p.Key, p.Text, p.Section, p.Counts.Ok, p.Counts.Warn, p.Counts.Bad))],
                    [.. summary.Months.Select(m => new StoreCheckMonthStatisticDto(m.Month, m.Checks, Percent(m.Counts)))]));
            })
            .RequireAuthorization();
    }

    private static void MapPhotos(WebApplication app)
    {
        app.MapPost("/api/store-checks/{id:guid}/photos", async (Guid id, string? itemKey, HttpRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, IStoreCheckPhotoStorage storage, TimeProvider clock, CancellationToken ct) =>
            {
                var check = await FindDraftAsync(id, user, access, db, ct);
                var template = (await TemplatesAsync(db, [check.TemplateVersion], ct))[check.TemplateVersion];
                if (itemKey is null || !StoreCheckCatalog.AllowsPhoto(template, itemKey))
                {
                    throw ApiException.Validation("itemKey", "Zu diesem Punkt gibt es keine Fotos.");
                }

                if (!request.HasFormContentType || (await request.ReadFormAsync(ct)).Files.GetFile("file") is not { } file)
                {
                    throw ApiException.BadRequest("Es wurde keine Datei übermittelt.");
                }

                if (file.Length == 0 || file.Length > StoreCheckRules.MaxPhotoBytes)
                {
                    throw ApiException.Validation("file", "Die Datei ist leer oder zu groß. Erlaubt sind höchstens 5 MB.");
                }

                if (await db.StoreCheckPhotos.CountAsync(p => p.CheckId == check.Id && p.ItemKey == itemKey, ct) >= StoreCheckRules.MaxPhotosPerKey)
                {
                    throw ApiException.Validation("file", $"Höchstens {StoreCheckRules.MaxPhotosPerKey} Fotos je Punkt.");
                }

                await using var stream = file.OpenReadStream();
                var header = new byte[FaqImageFormat.HeaderLength];
                var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
                var extension = FaqImageFormat.DetectExtension(header.AsSpan(0, read)) ?? throw ApiException.Validation("file", "Nur PNG-, JPEG- oder WebP-Bilder sind erlaubt.");
                stream.Position = 0;
                var photo = new StoreCheckPhotoRecord { CheckId = check.Id, ItemKey = itemKey, Extension = extension, UploadedBy = Me(user), UploadedAt = clock.GetUtcNow() };
                await storage.SaveAsync(photo.Id, extension, stream, ct);
                db.StoreCheckPhotos.Add(photo);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new StoreCheckPhotoCreatedDto(photo.Id));
            })
            .RequireAuthorization();

        app.MapGet("/api/store-checks/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId, ClaimsPrincipal user, ReportAccess access, HttpContext http, PortalDbContext db, IStoreCheckPhotoStorage storage, CancellationToken ct) =>
            {
                await FindAsync(id, user, access, db, ct);
                var photo = await db.StoreCheckPhotos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId && p.CheckId == id, ct) ?? throw ApiException.NotFound();
                var stream = storage.Open(photo.Id, photo.Extension) ?? throw ApiException.NotFound();
                http.Response.Headers.XContentTypeOptions = "nosniff";
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.Stream(stream, FaqImageFormat.ContentType(photo.Extension));
            })
            .RequireAuthorization();

        app.MapDelete("/api/store-checks/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, IStoreCheckPhotoStorage storage, CancellationToken ct) =>
            {
                await FindDraftAsync(id, user, access, db, ct);
                var photo = await db.StoreCheckPhotos.FirstOrDefaultAsync(p => p.Id == photoId && p.CheckId == id, ct) ?? throw ApiException.NotFound();
                db.StoreCheckPhotos.Remove(photo);
                await db.SaveChangesAsync(ct);
                storage.Delete(photo.Id, photo.Extension);
                return Answer.NoContent();
            })
            .RequireAuthorization();
    }

    // ------------------------------------------------------------------ helpers

    private sealed record TemplateVersion(int Version, IReadOnlyList<StoreCheckSection> Sections, DateTimeOffset? CreatedAt, Guid? CreatedBy);

    private static IReadOnlyList<StoreCheckSection> SectionsOf(StoreCheckTemplateRecord record) =>
        JsonSerializer.Deserialize<List<StoreCheckSection>>(record.SectionsJson, ContentJson) ?? [];

    /// <summary>The newest saved version, or version 0 (the built-in catalog) if nobody has changed the points yet.</summary>
    private static async Task<TemplateVersion> CurrentTemplateAsync(PortalDbContext db, CancellationToken ct) =>
        await db.StoreCheckTemplates.AsNoTracking().OrderByDescending(t => t.Version).FirstOrDefaultAsync(ct) is { } record
            ? new(record.Version, SectionsOf(record), record.CreatedAt, record.CreatedBy)
            : new(0, StoreCheckCatalog.Sections, null, null);

    private static async Task<Dictionary<int, IReadOnlyList<StoreCheckSection>>> TemplatesAsync(PortalDbContext db, IEnumerable<int> versions, CancellationToken ct)
    {
        var wanted = versions.Distinct().ToArray();
        var records = await db.StoreCheckTemplates.AsNoTracking().Where(t => wanted.Contains(t.Version)).ToListAsync(ct);
        var templates = records.ToDictionary(t => t.Version, SectionsOf);
        templates[0] = StoreCheckCatalog.Sections;
        return templates;
    }

    /// <summary>Every point that ever existed, with its newest wording: removed points still count for the checks that had them.</summary>
    private static async Task<IReadOnlyList<StoreCheckSection>> EveryPointAsync(PortalDbContext db, CancellationToken ct)
    {
        var records = await db.StoreCheckTemplates.AsNoTracking().OrderByDescending(t => t.Version).ToListAsync(ct);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sections = new List<(string Key, string Title, StoreCheckScope Scope, List<StoreCheckItem> Items)>();
        foreach (var section in records.SelectMany(SectionsOf).Concat(StoreCheckCatalog.Sections))
        {
            var index = sections.FindIndex(s => s.Key == section.Key);
            if (index < 0)
            {
                sections.Add((section.Key, section.Title, section.Scope, []));
                index = sections.Count - 1;
            }

            sections[index].Items.AddRange(section.Items.Where(i => seen.Add(i.Key)));
        }

        return [.. sections.Select(s => new StoreCheckSection(s.Key, s.Title, s.Scope, null, s.Items))];
    }

    private static int? Percent(StoreCheckCounts counts) => StoreCheckStatistics.Percent(counts.Ok, counts.Warn, counts.Bad);

    private static ApiException TemplateChanged() => ApiException.Conflict("Die Prüfpunkte wurden inzwischen geändert. Bitte neu laden.");

    /// <summary>Own checks of the stores one may audit and completed checks of the stores one may read; <c>null</c> without either right.</summary>
    private static IQueryable<StoreCheckRecord>? Visible(ClaimsPrincipal user, ReportAccess access, PortalDbContext db)
    {
        var submit = access.ReachOf(user, PortalPrivileges.StoreCheckSubmit);
        var read = access.ReachOf(user, PortalPrivileges.StoreCheckRead);
        if (submit is null && read is null)
        {
            return null;
        }

        var me = Me(user);
        var ownAll = submit is { Unrestricted: true };
        var readAll = read is { Unrestricted: true };
        var ownStores = submit?.StoreIds.ToArray() ?? [];
        var readStores = read?.StoreIds.ToArray() ?? [];
        return db.StoreChecks.Where(c =>
            (c.AuditorId == me && (ownAll || ownStores.Contains(c.StoreId)))
            || (c.CompletedAt != null && (readAll || readStores.Contains(c.StoreId))));
    }

    /// <summary>Visible check; a completed one out of reach is 403, everything else (also a foreign draft) 404.</summary>
    private static async Task<StoreCheckRecord> FindAsync(Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        var query = Visible(user, access, db) ?? throw Forbidden("read");
        return await query.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw (await db.StoreChecks.AnyAsync(c => c.Id == id && c.CompletedAt != null, ct) ? Forbidden("read") : ApiException.NotFound());
    }

    private static async Task<StoreCheckRecord> FindDraftAsync(Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        var check = await FindAsync(id, user, access, db, ct);
        if (!IsOwn(check, user, access))
        {
            throw Forbidden("update");
        }

        return check.CompletedAt is null ? check : throw ApiException.Conflict("Der Filialcheck ist abgeschlossen und kann nicht mehr geändert werden.");
    }

    private static bool IsOwn(StoreCheckRecord check, ClaimsPrincipal user, ReportAccess access) =>
        check.AuditorId == Me(user)
        && access.ReachOf(user, PortalPrivileges.StoreCheckSubmit) is { } reach
        && (reach.Unrestricted || reach.StoreIds.Contains(check.StoreId));

    private static void EnsureVersion(StoreCheckRecord check, int? version)
    {
        if (version != check.Version)
        {
            throw ApiException.Conflict("Der Filialcheck wurde inzwischen geändert. Bitte neu laden.");
        }
    }

    private static async Task SaveAsync(PortalDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw ApiException.Conflict("Der Filialcheck wurde inzwischen geändert. Bitte neu laden.");
        }
    }

    private static void CheckTypeAndDate(Validator validator, StoreCheckType type, DateOnly? visitDate, DateOnly today)
    {
        if (type == StoreCheckType.Unknown)
        {
            validator.Add("type", "Bitte den Filialtyp wählen.");
        }

        if (visitDate is not { } date || !StoreCheckRules.IsValidVisitDate(date, today))
        {
            validator.Add("visitDate", "Bitte ein Besuchsdatum angeben, das nicht in der Zukunft liegt.");
        }
    }

    private static async Task<StoreCheckDto> ToDtoAsync(StoreCheckRecord check, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        var store = (await StoresAsync(db, [check.StoreId], ct)).GetValueOrDefault(check.StoreId);
        var people = await PeopleAsync(db, [check.AuditorId], ct);
        var photos = await db.StoreCheckPhotos.AsNoTracking().Where(p => p.CheckId == check.Id).OrderBy(p => p.UploadedAt).Select(p => new StoreCheckPhotoDto(p.Id, p.ItemKey)).ToListAsync(ct);
        return new StoreCheckDto(
            check.Id, check.StoreId, store?.Number ?? "", store?.Name ?? "", check.Type, check.VisitDate, Status(check), people.GetValueOrDefault(check.AuditorId), check.Version,
            check.CompletedAt is null && IsOwn(check, user, access), check.CompletedAt, Read(check), photos,
            (await TemplatesAsync(db, [check.TemplateVersion], ct))[check.TemplateVersion]);
    }

    private static async Task<Dictionary<Guid, StoreCheckStoreDto>> StoresAsync(PortalDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToArray();
        return await db.Stores.AsNoTracking().Where(s => wanted.Contains(s.StoreId))
            .ToDictionaryAsync(s => s.StoreId, s => new StoreCheckStoreDto(s.StoreId, s.StoreNumber, s.Name), ct);
    }

    private static async Task<Dictionary<Guid, string>> PeopleAsync(PortalDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToArray();
        return await db.People.AsNoTracking().Where(p => wanted.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
    }

    private static StoreCheckContent Read(StoreCheckRecord check) => JsonSerializer.Deserialize<StoreCheckContent>(check.ContentJson, ContentJson) ?? new();

    private static string Status(StoreCheckRecord check) => check.CompletedAt is null ? "draft" : "completed";

    private static DateOnly Today(LogbookOptions options, TimeProvider clock) => ChangeCountRules.DayOf(clock.GetUtcNow(), options.Zone);

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static ApiException Forbidden(string action) => new(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message(action));
}
