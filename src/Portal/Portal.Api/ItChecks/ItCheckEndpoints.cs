using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.Faqs;
using Portal.Core.ItChecks;
using Portal.Infrastructure;
using Portal.Infrastructure.ItChecks;
using Shared.Authorization;

namespace Portal.Api.ItChecks;

public sealed record ItCheckDto(
    Guid Id, string Month, string Scan, string Updates, string? Note, DateTimeOffset SubmittedAt, Guid ScanImageId, Guid UpdatesImageId, bool NeedsAttention, string Review,
    string? ReviewNote, DateTimeOffset? ReviewedAt, DateTimeOffset? EditedByItAt);

public sealed record ItCheckHistoryDto(string Month, string MonthName, string Scan, string Updates, DateTimeOffset SubmittedAt, bool NeedsAttention, string Review);

/// <summary><c>Status</c>: <c>open</c>, <c>overdue</c> (past the due day) or <c>done</c>.</summary>
public sealed record MyItCheckDto(string Month, string MonthName, DateOnly DueOn, bool Overdue, string Status, ItCheckDto? Check, IReadOnlyList<ItCheckHistoryDto> History, bool RemindersEnabled);

public sealed record SaveItCheckRequest(string? Scan, string? Updates, string? Note, Guid? ScanImageId, Guid? UpdatesImageId);

public sealed record ItCheckImageDto(Guid Id);

public sealed record ReviewItCheckRequest(string? Note);

/// <summary>The IT changes an entry: the results and the note of the person, and its own state (<c>none</c>, <c>open</c>, <c>resolved</c>) with a note.</summary>
public sealed record EditItCheckRequest(string? Scan, string? Updates, string? Note, string? Review, string? ReviewNote);

public sealed record ItCheckSettingsDto(bool Enabled, int ReminderDay, int DueDay);

public sealed record ItCheckCountsDto(int Participants, int Done, int Open, int Overdue, int Attention, int Resolved);

/// <summary><c>State</c>: <c>open</c>, <c>overdue</c> (no confirmation, past the due day), <c>done</c>, <c>attention</c> (open for the IT) or <c>resolved</c>.</summary>
public sealed record ItCheckRowDto(
    Guid EmployeeId, string Name, string PersonnelNumber, string State, Guid? CheckId, string? Scan, string? Updates, string? Note, DateTimeOffset? SubmittedAt, Guid? ScanImageId,
    Guid? UpdatesImageId, string Review, string? ReviewNote);

/// <summary>A row of the statistic: only whether the person confirmed (<c>done</c>, <c>open</c>, <c>overdue</c>), never the results, notes or screenshots.</summary>
public sealed record ItCheckStatisticRowDto(string Name, string PersonnelNumber, string State, DateTimeOffset? SubmittedAt);

public sealed record ItCheckStatisticsDto(string Month, string MonthName, DateOnly DueOn, bool Overdue, ItCheckCountsDto Counts, IReadOnlyList<ItCheckStatisticRowDto> Rows);

public sealed record ItCheckOverviewDto(string Month, string MonthName, DateOnly DueOn, bool Overdue, ItCheckCountsDto Counts, IReadOnlyList<ItCheckRowDto> Rows);

/// <summary>
/// The monthly IT security check of the Head Office (decision 57). The people with <c>itcheck:submit</c> confirm once a month that they ran a complete virus scan and the
/// updates, whether anything was found, with two screenshots; the IT (<c>itcheck:manage</c>) sees everybody, handles what needs attention, sets the reminders and exports
/// the monthly report as a PDF. Screenshots are visible to the person and the IT only. Class 2: the data stays in the Portal.
/// </summary>
public static class ItCheckEndpoints
{
    public static WebApplication MapItCheckEndpoints(this WebApplication app)
    {
        var submit = AppPolicies.Privilege(PortalPrivileges.ItCheckSubmit);
        var manage = AppPolicies.Privilege(PortalPrivileges.ItCheckManage);

        MapOwn(app, submit);
        MapIt(app, manage);
        return app;
    }

    // ------------------------------------------------------------------ the person
    private static void MapOwn(WebApplication app, string submit)
    {
        app.MapGet("/api/it-checks/me", async (ClaimsPrincipal user, ItCheckService service, PortalDbContext db, CancellationToken ct) =>
            {
                var me = Me(user);
                var settings = await service.GetSettingsAsync(ct);
                var month = ItCheckRules.MonthOf(service.Today);
                var all = await db.ItChecks.AsNoTracking().Where(c => c.EmployeeId == me).OrderByDescending(c => c.Month).Take(13).ToListAsync(ct);
                var current = all.FirstOrDefault(c => c.Month == month);
                var overdue = current is null && ItCheckRules.IsOverdue(month, settings.DueDay, service.Today);
                return Answer.Ok(new MyItCheckDto(
                    ItCheckRules.FormatMonth(month), ItCheckReport.MonthName(month), ItCheckRules.DueOn(month, settings.DueDay), overdue, current is not null ? "done" : overdue ? "overdue" : "open",
                    current is null ? null : ToDto(current), [.. all.Where(c => c.Month != month).Select(c => new ItCheckHistoryDto(
                        ItCheckRules.FormatMonth(c.Month), ItCheckReport.MonthName(c.Month), c.Scan.ToString().ToLowerInvariant(), c.Updates.ToString().ToLowerInvariant(), c.SubmittedAt,
                        ItCheckRules.NeedsHandling(c.Scan, c.Updates, c.Review), c.Review.ToString().ToLowerInvariant()))], settings.Enabled));
            })
            .RequireAuthorization(submit);

        // A screenshot is uploaded first and named in the confirmation afterwards (like the photos of the seals).
        app.MapPost("/api/it-checks/screenshots", async (HttpRequest request, ClaimsPrincipal user, PortalDbContext db, IItCheckImageStorage storage, TimeProvider clock, CancellationToken ct) =>
            {
                if (!request.HasFormContentType || (await request.ReadFormAsync(ct)).Files.GetFile("file") is not { } file)
                {
                    throw ApiException.BadRequest("Es wurde keine Datei übermittelt.");
                }

                if (file.Length == 0 || file.Length > FaqImageFormat.MaxBytes)
                {
                    throw ApiException.Validation("file", "Die Datei ist leer oder zu groß. Erlaubt sind höchstens 5 MB.");
                }

                await using var stream = file.OpenReadStream();
                var header = new byte[FaqImageFormat.HeaderLength];
                var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
                var extension = FaqImageFormat.DetectExtension(header.AsSpan(0, read)) ?? throw ApiException.Validation("file", "Nur PNG-, JPEG- oder WebP-Bilder sind erlaubt.");
                stream.Position = 0;
                var image = new ItCheckImageRecord { Extension = extension, UploadedBy = Me(user), UploadedAt = clock.GetUtcNow() };
                await storage.SaveAsync(image.Id, extension, stream, ct);
                db.ItCheckImages.Add(image);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new ItCheckImageDto(image.Id));
            })
            .RequireAuthorization(submit);

        // Confirms (or corrects) the check of the running month.
        app.MapPut("/api/it-checks/me", async (SaveItCheckRequest request, ClaimsPrincipal user, ItCheckService service, ItCheckNotifier notifier, IItCheckImageStorage storage, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var month = ItCheckRules.MonthOf(service.Today);
                var scan = ItCheckRules.ParseScan(request.Scan);
                var updates = ItCheckRules.ParseUpdates(request.Updates);
                var existing = await db.ItChecks.FirstOrDefaultAsync(c => c.EmployeeId == me && c.Month == month, ct);
                var problems = ItCheckRules.ValidateSubmission(scan, updates, request.Note, request.ScanImageId is not null, request.UpdatesImageId is not null).ToList();
                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var scanImage = await TakeImageAsync(request.ScanImageId!.Value, "scanImageId", me, existing, db, ct);
                var updatesImage = await TakeImageAsync(request.UpdatesImageId!.Value, "updatesImageId", me, existing, db, ct);
                if (scanImage.Id == updatesImage.Id)
                {
                    throw ApiException.Validation("updatesImageId", "Bitte zwei verschiedene Screenshots hochladen.");
                }

                var now = clock.GetUtcNow();
                var replaced = new List<Guid>();
                if (existing is null)
                {
                    existing = new ItCheckRecord { EmployeeId = me, Month = month };
                    db.ItChecks.Add(existing);
                }
                else
                {
                    replaced.AddRange(new[] { existing.ScanImageId, existing.UpdatesImageId }.Where(id => id != scanImage.Id && id != updatesImage.Id));
                }

                existing.Scan = scan;
                existing.Updates = updates;
                existing.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
                existing.SubmittedAt = now;
                existing.ScanImageId = scanImage.Id;
                existing.UpdatesImageId = updatesImage.Id;
                var attention = ItCheckRules.NeedsAttention(scan, updates);
                existing.Review = attention ? ItReviewState.Open : ItReviewState.None; // a correction starts the handling again
                existing.ReviewedBy = null;
                existing.ReviewedAt = null;
                existing.ReviewNote = null;
                scanImage.UsedAt = now;
                updatesImage.UsedAt = now;
                if (attention)
                {
                    notifier.AttentionTo(existing.Id, now, me);
                }

                var old = replaced.Count == 0 ? [] : await db.ItCheckImages.Where(i => replaced.Contains(i.Id)).ToListAsync(ct);
                db.ItCheckImages.RemoveRange(old);
                await db.SaveChangesAsync(ct);
                foreach (var image in old)
                {
                    storage.Delete(image.Id, image.Extension);
                }

                return Answer.Ok(ToDto(existing));
            })
            .RequireAuthorization(submit);

        // A screenshot: its owner and the IT (anybody else: not found).
        app.MapGet("/api/it-checks/images/{id:guid}", async (Guid id, ClaimsPrincipal user, ReportAccess access, HttpContext http, PortalDbContext db, IItCheckImageStorage storage, CancellationToken ct) =>
            {
                var image = await db.ItCheckImages.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);
                if (image is null || (image.UploadedBy != Me(user) && access.ReachOf(user, PortalPrivileges.ItCheckManage) is null))
                {
                    throw ApiException.NotFound();
                }

                var stream = storage.Open(image.Id, image.Extension) ?? throw ApiException.NotFound();
                http.Response.Headers.XContentTypeOptions = "nosniff";
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.Stream(stream, FaqImageFormat.ContentType(image.Extension));
            })
            .RequireAuthorization();
    }

    // ------------------------------------------------------------------ the IT
    private static void MapIt(WebApplication app, string manage)
    {
        app.MapGet("/api/it-checks/overview", async (string? month, ItCheckService service, PortalDbContext db, CancellationToken ct) =>
            {
                var m = ParseMonth(month, service);
                var settings = await service.GetSettingsAsync(ct);
                var rows = await RowsAsync(m, service, db, ct);
                var overdue = ItCheckRules.IsOverdue(m, settings.DueDay, service.Today);
                var attention = rows.Count(r => r.State == "attention");
                return Answer.Ok(new ItCheckOverviewDto(
                    ItCheckRules.FormatMonth(m), ItCheckReport.MonthName(m), ItCheckRules.DueOn(m, settings.DueDay), overdue,
                    new ItCheckCountsDto(rows.Count, rows.Count(r => r.CheckId is not null), rows.Count(r => r.CheckId is null), rows.Count(r => r.State == "overdue"), attention, rows.Count(r => r.State == "resolved")), rows));
            })
            .RequireAuthorization(manage);

        app.MapPost("/api/it-checks/{id:guid}/review", async (Guid id, ReviewItCheckRequest request, ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await db.ItChecks.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound();
                if (row.Review != ItReviewState.Open)
                {
                    throw ApiException.Conflict("Dieser Eintrag braucht keine Bearbeitung oder ist schon erledigt.");
                }

                if (request.Note is { } note && note.Trim().Length > ItCheckRules.MaxNote)
                {
                    throw ApiException.Validation("note", $"Die Notiz ist zu lang (höchstens {ItCheckRules.MaxNote} Zeichen).");
                }

                row.Review = ItReviewState.Resolved;
                row.ReviewedBy = Me(user);
                row.ReviewedAt = clock.GetUtcNow();
                row.ReviewNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization(manage);

        // The IT edits an entry in any direction: results, the note of the person and its own state (a false alarm becomes "handled", a mistake is corrected).
        app.MapPut("/api/it-checks/{id:guid}", async (Guid id, EditItCheckRequest request, ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await db.ItChecks.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound();
                var scan = ItCheckRules.ParseScan(request.Scan);
                var updates = ItCheckRules.ParseUpdates(request.Updates);
                var review = ItCheckRules.ParseReview(request.Review);
                var problems = ItCheckRules.ValidateEdit(scan, updates, request.Note, review, request.ReviewNote);
                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
                var now = clock.GetUtcNow();
                if (row.Scan != scan || row.Updates != updates || row.Note != note)
                {
                    row.EditedByItAt = now; // the person's own words were changed: that is said
                }

                row.Scan = scan;
                row.Updates = updates;
                row.Note = note;
                row.Review = review;
                if (review == ItReviewState.None)
                {
                    row.ReviewedBy = null;
                    row.ReviewedAt = null;
                    row.ReviewNote = null;
                }
                else
                {
                    row.ReviewedBy = Me(user);
                    row.ReviewedAt = now;
                    row.ReviewNote = string.IsNullOrWhiteSpace(request.ReviewNote) ? null : request.ReviewNote.Trim();
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization(manage);

        // The IT looks at the screenshots and finds something although the person said all was fine (or wants to look at a handled entry again): it flags the entry.
        app.MapPost("/api/it-checks/{id:guid}/flag", async (Guid id, ReviewItCheckRequest request, ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await db.ItChecks.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound();
                if (row.Review == ItReviewState.Open)
                {
                    throw ApiException.Conflict("Dieser Eintrag ist schon als \"braucht Aufmerksamkeit\" markiert.");
                }

                if (string.IsNullOrWhiteSpace(request.Note))
                {
                    throw ApiException.Validation("note", "Bitte kurz beschreiben, was auf den Screenshots aufgefallen ist.");
                }

                if (request.Note.Trim().Length > ItCheckRules.MaxNote)
                {
                    throw ApiException.Validation("note", $"Die Notiz ist zu lang (höchstens {ItCheckRules.MaxNote} Zeichen).");
                }

                row.Review = ItReviewState.Open;
                row.ReviewedBy = Me(user);
                row.ReviewedAt = clock.GetUtcNow();
                row.ReviewNote = request.Note.Trim();
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization(manage);

        app.MapGet("/api/it-checks/settings", async (ItCheckService service, CancellationToken ct) =>
                Answer.Ok(ToDto(await service.GetSettingsAsync(ct))))
            .RequireAuthorization(manage);

        app.MapPut("/api/it-checks/settings", async (ItCheckSettingsDto request, ItCheckService service, PortalDbContext db, CancellationToken ct) =>
            {
                var problems = ItCheckRules.ValidateSettings(request.ReminderDay, request.DueDay);
                if (problems.Count > 0)
                {
                    throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
                }

                var row = await db.ItCheckSettings.FirstOrDefaultAsync(ct);
                if (row is null)
                {
                    row = new ItCheckSettingsRecord();
                    db.ItCheckSettings.Add(row);
                }

                row.Enabled = request.Enabled;
                row.ReminderDay = request.ReminderDay;
                row.DueDay = request.DueDay;
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization(manage);

        // The statistic (Statistik > Sicherheitscheck): who confirmed and who did not, without any result. For the IT and for the holders of itcheck:read-report.
        app.MapGet("/api/it-checks/statistics", async (string? month, ClaimsPrincipal user, ReportAccess access, ItCheckService service, PortalDbContext db, CancellationToken ct) =>
            {
                EnsureReader(user, access);
                var m = ParseMonth(month, service);
                var settings = await service.GetSettingsAsync(ct);
                var rows = await RowsAsync(m, service, db, ct);
                var overdue = ItCheckRules.IsOverdue(m, settings.DueDay, service.Today);
                return Answer.Ok(new ItCheckStatisticsDto(
                    ItCheckRules.FormatMonth(m), ItCheckReport.MonthName(m), ItCheckRules.DueOn(m, settings.DueDay), overdue,
                    new ItCheckCountsDto(rows.Count, rows.Count(r => r.CheckId is not null), rows.Count(r => r.CheckId is null), rows.Count(r => r.State == "overdue"), rows.Count(r => r.State == "attention"), rows.Count(r => r.State == "resolved")),
                    [.. rows.Select(r => new ItCheckStatisticRowDto(r.Name, r.PersonnelNumber, r.CheckId is null ? (r.State == "overdue" ? "overdue" : "open") : "done", r.SubmittedAt))]));
            })
            .RequireAuthorization();

        // The monthly report for the whole Head Office team as a PDF (for the IT and for the holders of itcheck:read-report).
        app.MapGet("/api/it-checks/report", async (string? month, ClaimsPrincipal user, ReportAccess access, ItCheckService service, PortalDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct) =>
            {
                EnsureReader(user, access);
                var m = ParseMonth(month, service);
                var checks = await db.ItChecks.AsNoTracking().Where(c => c.Month == m).ToDictionaryAsync(c => c.EmployeeId, ct);
                var rows = (await RowsAsync(m, service, db, ct)).Select(r =>
                {
                    checks.TryGetValue(r.EmployeeId, out var c);
                    return new ItCheckReportRow(
                        r.Name, r.PersonnelNumber, c is null ? null : DateOnly.FromDateTime(c.SubmittedAt.ToLocalTime().DateTime), c?.Scan, c?.Updates, c?.Note, c?.Review ?? ItReviewState.None, c?.ReviewNote);
                }).ToList();
                var bytes = ItCheckReport.Build(m, clock.GetUtcNow(), rows);
                var fileName = $"it-sicherheit-{ItCheckRules.FormatMonth(m)}.pdf";
                http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = fileName, FileName = fileName }.ToString();
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.File(bytes, "application/pdf");
            })
            .RequireAuthorization();
    }

    /// <summary>The IT (<c>itcheck:manage</c>) or a holder of <c>itcheck:read-report</c>; everybody else gets 403.</summary>
    private static void EnsureReader(ClaimsPrincipal user, ReportAccess access)
    {
        if (access.ReachOf(user, PortalPrivileges.ItCheckManage) is null && access.ReachOf(user, PortalPrivileges.ItCheckReadReport) is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
        }
    }

    // ------------------------------------------------------------------ helpers
    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    /// <summary>The month of a request ("2026-10", default: this month); a month that has not begun is refused.</summary>
    private static DateOnly ParseMonth(string? text, ItCheckService service)
    {
        var current = ItCheckRules.MonthOf(service.Today);
        if (string.IsNullOrWhiteSpace(text))
        {
            return current;
        }

        if (!ItCheckRules.TryParseMonth(text, out var month))
        {
            throw ApiException.Validation("month", "Bitte den Monat als JJJJ-MM angeben, zum Beispiel 2026-10.");
        }

        return month > current ? throw ApiException.Validation("month", "Dieser Monat hat noch nicht begonnen.") : month;
    }

    private static async Task<ItCheckImageRecord> TakeImageAsync(Guid id, string field, Guid me, ItCheckRecord? existing, PortalDbContext db, CancellationToken ct)
    {
        var image = await db.ItCheckImages.FirstOrDefaultAsync(i => i.Id == id, ct);
        var ownOfThisMonth = existing is not null && (existing.ScanImageId == id || existing.UpdatesImageId == id);
        if (image is null || image.UploadedBy != me || (image.UsedAt is not null && !ownOfThisMonth))
        {
            throw ApiException.Validation(field, "Der Screenshot ist unbekannt oder wurde schon verwendet. Bitte noch einmal hochladen.");
        }

        return image;
    }

    /// <summary>Everybody who counts for the month: the holders of the right who have not left, and anybody who confirmed that month.</summary>
    private static async Task<List<ItCheckRowDto>> RowsAsync(DateOnly month, ItCheckService service, PortalDbContext db, CancellationToken ct)
    {
        var settings = await service.GetSettingsAsync(ct);
        var checks = await db.ItChecks.AsNoTracking().Where(c => c.Month == month).ToDictionaryAsync(c => c.EmployeeId, ct);
        var ids = (await service.ParticipantsAsync(ct)).Concat(checks.Keys).Distinct().ToList();
        var people = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, ct);
        var overdue = ItCheckRules.IsOverdue(month, settings.DueDay, service.Today);
        return [.. ids.Select(id =>
        {
            people.TryGetValue(id, out var person);
            checks.TryGetValue(id, out var c);
            var state = c is null ? (overdue ? "overdue" : "open") : c.Review == ItReviewState.Open ? "attention" : c.Review == ItReviewState.Resolved ? "resolved" : "done";
            return new ItCheckRowDto(
                id, person?.Name ?? string.Empty, person?.PersonnelNumber ?? string.Empty, state, c?.Id, c?.Scan.ToString().ToLowerInvariant(), c?.Updates.ToString().ToLowerInvariant(), c?.Note, c?.SubmittedAt,
                c?.ScanImageId, c?.UpdatesImageId, (c?.Review ?? ItReviewState.None).ToString().ToLowerInvariant(), c?.ReviewNote);
        }).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static ItCheckDto ToDto(ItCheckRecord c) => new(
        c.Id, ItCheckRules.FormatMonth(c.Month), c.Scan.ToString().ToLowerInvariant(), c.Updates.ToString().ToLowerInvariant(), c.Note, c.SubmittedAt, c.ScanImageId, c.UpdatesImageId,
        ItCheckRules.NeedsHandling(c.Scan, c.Updates, c.Review), c.Review.ToString().ToLowerInvariant(), c.ReviewNote, c.ReviewedAt, c.EditedByItAt);

    private static ItCheckSettingsDto ToDto(ItCheckSettingsRecord s) => new(s.Enabled, s.ReminderDay, s.DueDay);

}
