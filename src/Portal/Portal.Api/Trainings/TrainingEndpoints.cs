using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.Faqs;
using Portal.Core.Quiz;
using Portal.Core.Trainings;
using Portal.Infrastructure;
using Portal.Infrastructure.Trainings;
using Shared.Authorization;

namespace Portal.Api.Trainings;

public sealed record TrainingParticipantsDto(int Assigned, int Open, int Overdue, int Done);

public sealed record TrainingCourseDto(
    Guid Id, string Name, string Description, string OwnerRole, bool IsActive, int QuestionsPerRun, int PassThreshold, int RefreshMonths, int DueDays, bool AssignOnHire,
    bool HasDocument, string? DocumentName, long? DocumentLength, int ActiveQuestions, int TotalQuestions, bool BankIsSmall, bool HasContent, TrainingParticipantsDto Participants, bool RequiresSignature);

public sealed record SaveTrainingRequest(
    string? Name, string? Description, string? OwnerRole, bool? IsActive, int? QuestionsPerRun, int? PassThreshold, int? RefreshMonths, int? DueDays, bool? AssignOnHire, bool? RequiresSignature = null);

public sealed record TrainingOptionDto(Guid Id, string Text, bool Correct);

public sealed record TrainingQuestionDto(Guid Id, string Text, string Kind, bool IsActive, DateTimeOffset ChangedAt, IReadOnlyList<TrainingOptionDto> Options);

public sealed record TrainingOptionRequest(string? Text, bool Correct);

public sealed record SaveTrainingQuestionRequest(string? Text, string? Kind, bool? IsActive, List<TrainingOptionRequest>? Options);

public sealed record AssignTrainingRequest(List<Guid>? EmployeeIds, List<Guid>? StoreIds = null);

public sealed record TrainingAssignResultDto(int Created, int Skipped);

public sealed record TrainingPersonDto(Guid EmployeeId, string Name, string PersonnelNumber);

/// <summary>A training of the person: <c>Step</c> says what is next (<c>read</c>, <c>quiz</c>, <c>done</c>).</summary>
public sealed record MyTrainingDto(
    Guid AssignmentId, Guid CourseId, string Name, string Description, DateOnly DueOn, string State, bool Overdue, string Reason, bool HasDocument, string? DocumentName, bool NeedsReading,
    DateTimeOffset? ReadAt, bool HasQuiz, int QuestionsPerRun, int PassThreshold, string Step, DateTimeOffset? CompletedAt, Guid? OpenRunId, int? LastCorrect, int? LastAsked, bool? LastPassed, bool RequiresSignature);

/// <summary>Confirming the reading; <c>Signature</c> is the drawn signature as a PNG in base64 (a data URL is fine), required when the training asks for it.</summary>
public sealed record ReadTrainingRequest(string? Signature);

public sealed record TrainingRunOptionDto(Guid Id, string Text, bool Selected, bool? Correct);

public sealed record TrainingRunQuestionDto(Guid Id, string Text, string Kind, string? Grade, IReadOnlyList<TrainingRunOptionDto> Options);

/// <summary>A run: while it is open the options carry no solution (<c>Correct</c> and <c>Grade</c> are empty); after the submission they do.</summary>
public sealed record TrainingRunDto(
    Guid Id, Guid AssignmentId, string CourseName, int Asked, int Threshold, DateTimeOffset StartedAt, DateTimeOffset? SubmittedAt, int? Correct, bool? Passed,
    IReadOnlyList<TrainingRunQuestionDto> Questions);

public sealed record TrainingAnswerRequest(Guid? QuestionId, List<Guid>? OptionIds);

public sealed record SaveTrainingAnswersRequest(List<TrainingAnswerRequest>? Answers);

public sealed record TrainingParticipantDto(
    Guid AssignmentId, Guid EmployeeId, string Name, string PersonnelNumber, string Reason, DateTimeOffset AssignedAt, DateOnly DueOn, string State, DateTimeOffset? ReadAt,
    DateTimeOffset? CompletedAt, int? LastCorrect, int? LastAsked, DateTimeOffset? SignedAt);

/// <summary>
/// The trainings (decision 56): additional quizzes of the Head Office with a PDF that is read first. The roles of the Head Office (<c>training:create</c>) create
/// them; <b>the role that creates a training maintains it</b> (questions, document, settings, assignment, results), the administration
/// (<c>training:manage-all</c>) all. Everybody (<c>training:take-own</c>) reads the document, confirms it and takes the quiz; the solutions leave the service only
/// after the submission. Results are class 2 and stay in the Portal.
/// </summary>
public static class TrainingEndpoints
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public static WebApplication MapTrainingEndpoints(this WebApplication app)
    {
        var take = AppPolicies.Privilege(PortalPrivileges.TrainingTake);
        var create = AppPolicies.Privilege(PortalPrivileges.TrainingCreate);

        MapCourses(app, create);
        MapDocument(app, create);
        MapQuestions(app, create);
        MapAssignmentAndResults(app, create);
        MapTaking(app, take);
        return app;
    }

    // ------------------------------------------------------------------ courses
    private static void MapCourses(WebApplication app, string create)
    {
        // The roles a person can pick for a new training: their own (the administration: all that exist), without the roles everybody has.
        app.MapGet("/api/trainings/roles", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var roles = ManagesAll(user, access)
                    ? (await db.PersonRoles.AsNoTracking().ToListAsync(ct)).SelectMany(r => r.Roles).Distinct(StringComparer.Ordinal)
                    : await RolesOfAsync(Me(user), db, ct);
                return Answer.Ok(roles.Where(r => !TrainingRules.EveryoneRoles.Contains(r)).Order(StringComparer.CurrentCultureIgnoreCase).ToList());
            })
            .RequireAuthorization(create);

        // Name search for the people to assign a training to (from the copy of the employees; class 1: name and personnel number).
        app.MapGet("/api/trainings/people", async (string? query, PortalDbContext db, CancellationToken ct) =>
            {
                var text = (query ?? string.Empty).Trim();
                if (text.Length < 2)
                {
                    return Answer.Ok(Array.Empty<TrainingPersonDto>());
                }

                var pattern = "%" + EscapeLike(text) + "%";
                var found = await db.People.AsNoTracking().Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.PersonnelNumber, pattern, "\\")).OrderBy(p => p.Name).Take(20).ToListAsync(ct);
                return Answer.Ok(found.Select(p => new TrainingPersonDto(p.EmployeeId, p.Name, p.PersonnelNumber)));
            })
            .RequireAuthorization(create);

        // The stores that can be assigned as a whole.
        app.MapGet("/api/trainings/stores", async (PortalDbContext db, TrainingService service, CancellationToken ct) =>
                Answer.Ok(await StoreAssignment.ListAsync(db, service.Today, _ => true, ct)))
            .RequireAuthorization(create);

        // The statistic (Statistik > Schulungen): the trainings of the own roles (all with the administration) with how many were assigned, are done, open and overdue.
        // For the holders of training:read-results and the team that maintains trainings.
        app.MapGet("/api/trainings/results", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TrainingService service, CancellationToken ct) =>
            {
                if (!Creates(user, access) && !CanReadResults(user, access))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var roles = await RolesOfAsync(Me(user), db, ct);
                var all = ManagesAll(user, access);
                var courses = (await db.TrainingCourses.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Where(c => all || roles.Contains(c.OwnerRole)).ToList();
                return Answer.Ok(await ToDtosAsync(courses, db, service.Today, ct));
            })
            .RequireAuthorization();

        app.MapGet("/api/trainings/manage", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TrainingService service, CancellationToken ct) =>
            {
                var roles = await RolesOfAsync(Me(user), db, ct);
                var all = ManagesAll(user, access);
                var courses = (await db.TrainingCourses.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Where(c => all || roles.Contains(c.OwnerRole)).ToList();
                return Answer.Ok(await ToDtosAsync(courses, db, service.Today, ct));
            })
            .RequireAuthorization(create);

        app.MapPost("/api/trainings", async (SaveTrainingRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var perRun = request.QuestionsPerRun ?? 0;
                var threshold = request.PassThreshold ?? 0;
                var problems = Problems(request, perRun, threshold, 0).ToList();
                if (problems.Count == 0 && !await CanUseRoleAsync(request.OwnerRole!.Trim(), me, ManagesAll(user, access), db, ct))
                {
                    problems.Add(new("ownerRole", "Diese Rolle hast du nicht. Bitte eine deiner Rollen wählen."));
                }

                ThrowIfProblems(problems);
                var name = request.Name!.Trim();
                if (await db.TrainingCourses.AnyAsync(c => EF.Functions.ILike(c.Name, EscapeLike(name), "\\"), ct))
                {
                    throw ApiException.Conflict("Eine Schulung mit diesem Namen gibt es schon.");
                }

                var now = clock.GetUtcNow();
                var row = new TrainingCourseRecord
                {
                    Name = name, Description = request.Description?.Trim() ?? string.Empty, OwnerRole = request.OwnerRole!.Trim(), IsActive = request.IsActive ?? true,
                    QuestionsPerRun = perRun, PassThreshold = threshold, RefreshMonths = request.RefreshMonths ?? 0, DueDays = request.DueDays ?? 14, AssignOnHire = request.AssignOnHire ?? true,
                    RequiresSignature = request.RequiresSignature ?? false, CreatedBy = me, CreatedAt = now, UpdatedAt = now,
                };
                db.TrainingCourses.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created((await ToDtosAsync([row], db, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), ct))[0]);
            })
            .RequireAuthorization(create);

        app.MapPut("/api/trainings/{id:guid}", async (Guid id, SaveTrainingRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TrainingService service, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await MaintainedAsync(id, user, access, db, ct);
                var active = await db.TrainingQuestions.CountAsync(q => q.CourseId == id && q.IsActive, ct);
                var perRun = request.QuestionsPerRun ?? row.QuestionsPerRun;
                var threshold = request.PassThreshold ?? row.PassThreshold;
                var problems = Problems(request with { OwnerRole = request.OwnerRole ?? row.OwnerRole, Name = request.Name ?? row.Name, RefreshMonths = request.RefreshMonths ?? row.RefreshMonths, DueDays = request.DueDays ?? row.DueDays }, perRun, threshold, active).ToList();
                var ownerRole = (request.OwnerRole ?? row.OwnerRole).Trim();
                if (problems.Count == 0 && ownerRole != row.OwnerRole && !await CanUseRoleAsync(ownerRole, Me(user), ManagesAll(user, access), db, ct))
                {
                    problems.Add(new("ownerRole", "Diese Rolle hast du nicht. Bitte eine deiner Rollen wählen."));
                }

                var requiresSignature = request.RequiresSignature ?? row.RequiresSignature;
                ThrowIfProblems(problems);
                var name = (request.Name ?? row.Name).Trim();
                if (await db.TrainingCourses.AnyAsync(c => c.Id != id && EF.Functions.ILike(c.Name, EscapeLike(name), "\\"), ct))
                {
                    throw ApiException.Conflict("Eine Schulung mit diesem Namen gibt es schon.");
                }

                row.Name = name;
                row.Description = request.Description?.Trim() ?? row.Description;
                row.OwnerRole = ownerRole;
                row.IsActive = request.IsActive ?? row.IsActive;
                row.QuestionsPerRun = perRun;
                row.PassThreshold = threshold;
                row.RefreshMonths = request.RefreshMonths ?? row.RefreshMonths;
                row.DueDays = request.DueDays ?? row.DueDays;
                row.AssignOnHire = request.AssignOnHire ?? row.AssignOnHire;
                if (requiresSignature && !row.RequiresSignature && row.HasDocument)
                {
                    row.DocumentVersion++; // switched on later: whoever has not finished confirms the document again, now with a signature
                }

                row.RequiresSignature = requiresSignature;
                row.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                return Answer.Ok((await ToDtosAsync([row], db, service.Today, ct))[0]);
            })
            .RequireAuthorization(create);
    }

    // ------------------------------------------------------------------ the PDF
    private static void MapDocument(WebApplication app, string create)
    {
        app.MapPost("/api/trainings/{id:guid}/document", async (Guid id, HttpRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, ITrainingDocumentStorage storage, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await MaintainedAsync(id, user, access, db, ct);
                if (!request.HasFormContentType || (await request.ReadFormAsync(ct)).Files.GetFile("file") is not { } file)
                {
                    throw ApiException.BadRequest("Es wurde keine Datei übermittelt.");
                }

                if (file.Length == 0 || file.Length > TrainingLimits.MaxDocumentBytes)
                {
                    throw ApiException.Validation("file", "Die Datei ist leer oder zu groß. Erlaubt sind höchstens 10 MB.");
                }

                await using var content = new MemoryStream((int)file.Length);
                await using (var upload = file.OpenReadStream())
                {
                    await upload.CopyToAsync(content, ct);
                }

                var header = content.GetBuffer().AsSpan(0, (int)Math.Min(content.Length, FaqAttachmentFormat.HeaderLength));
                // only a real PDF (recognised from the content, never from the name or the type the client says)
                if (FaqAttachmentFormat.Detect(header, file.FileName, content) is not { Extension: "pdf" })
                {
                    throw ApiException.Validation("file", "Erlaubt ist nur eine PDF-Datei.");
                }

                var documentId = Guid.NewGuid();
                content.Position = 0;
                await storage.SaveAsync(documentId, content, ct);
                var old = row.DocumentId;
                row.DocumentId = documentId;
                row.DocumentName = FaqAttachmentFormat.CleanName(file.FileName, "pdf");
                row.DocumentLength = content.Length;
                row.DocumentVersion++; // whoever read an older one reads again
                row.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                if (old is { } previous)
                {
                    storage.Delete(previous);
                }

                return Answer.Ok(new { hasDocument = true, documentName = row.DocumentName, documentLength = row.DocumentLength });
            })
            .RequireAuthorization(create);

        app.MapDelete("/api/trainings/{id:guid}/document", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, ITrainingDocumentStorage storage, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await MaintainedAsync(id, user, access, db, ct);
                if (row.DocumentId is { } existing)
                {
                    row.DocumentId = null;
                    row.DocumentName = null;
                    row.DocumentLength = null;
                    row.DocumentVersion++;
                    row.UpdatedAt = clock.GetUtcNow();
                    await db.SaveChangesAsync(ct);
                    storage.Delete(existing);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization(create);

        // The PDF: for the people who have the training assigned and for the team that maintains it (anybody else: not found).
        app.MapGet("/api/trainings/{id:guid}/document", async (Guid id, ClaimsPrincipal user, ReportAccess access, HttpContext http, PortalDbContext db, ITrainingDocumentStorage storage, CancellationToken ct) =>
            {
                var row = await db.TrainingCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
                var me = Me(user);
                if (row?.DocumentId is not { } documentId || !(await MaintainsAsync(row, user, access, db, ct) || await db.TrainingAssignments.AnyAsync(a => a.CourseId == id && a.EmployeeId == me, ct)))
                {
                    throw ApiException.NotFound("Die Unterlage wurde nicht gefunden.");
                }

                var stream = storage.Open(documentId) ?? throw ApiException.NotFound("Die Unterlage wurde nicht gefunden.");
                // never interpreted by the browser: shown as a PDF in the tab, nothing else
                http.Response.Headers.XContentTypeOptions = "nosniff";
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                http.Response.Headers.CacheControl = "private, no-store";
                var name = row.DocumentName ?? "schulung.pdf";
                http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = name, FileName = name }.ToString();
                return Results.Stream(stream, "application/pdf");
            })
            .RequireAuthorization();
    }

    // ------------------------------------------------------------------ questions
    private static void MapQuestions(WebApplication app, string create)
    {
        app.MapGet("/api/trainings/{id:guid}/questions", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                await MaintainedAsync(id, user, access, db, ct);
                var questions = await db.TrainingQuestions.AsNoTracking().Include(q => q.Options).Where(q => q.CourseId == id).OrderBy(q => q.CreatedAt).ThenBy(q => q.Id).ToListAsync(ct);
                return Answer.Ok(questions.Select(ToDto));
            })
            .RequireAuthorization(create);

        app.MapPost("/api/trainings/{id:guid}/questions", async (Guid id, SaveTrainingQuestionRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                await MaintainedAsync(id, user, access, db, ct);
                var kind = Check(request);
                var now = clock.GetUtcNow();
                var row = new TrainingQuestionRecord { CourseId = id, Text = request.Text!.Trim(), Kind = kind, IsActive = request.IsActive ?? true, CreatedAt = now, ChangedAt = now, ChangedBy = Me(user) };
                row.Options = Options(row.Id, request.Options!);
                db.TrainingQuestions.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created(ToDto(row));
            })
            .RequireAuthorization(create);

        app.MapPut("/api/trainings/{id:guid}/questions/{questionId:guid}", async (Guid id, Guid questionId, SaveTrainingQuestionRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var course = await MaintainedAsync(id, user, access, db, ct);
                var row = await db.TrainingQuestions.Include(q => q.Options).FirstOrDefaultAsync(q => q.Id == questionId && q.CourseId == id, ct) ?? throw ApiException.NotFound();
                var kind = Check(request);
                var active = request.IsActive ?? row.IsActive;
                if (row.IsActive && !active)
                {
                    await EnsureCanTakeOutAsync(db, course, ct);
                }

                row.Text = request.Text!.Trim();
                row.Kind = kind;
                row.IsActive = active;
                row.ChangedAt = clock.GetUtcNow();
                row.ChangedBy = Me(user);
                db.TrainingOptions.RemoveRange(row.Options);
                row.Options = Options(row.Id, request.Options!);
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization(create);

        // "Löschen" takes the question out; it stays for the record and can come back.
        app.MapDelete("/api/trainings/{id:guid}/questions/{questionId:guid}", async (Guid id, Guid questionId, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var course = await MaintainedAsync(id, user, access, db, ct);
                var row = await db.TrainingQuestions.FirstOrDefaultAsync(q => q.Id == questionId && q.CourseId == id, ct) ?? throw ApiException.NotFound();
                if (row.IsActive)
                {
                    await EnsureCanTakeOutAsync(db, course, ct);
                    row.IsActive = false;
                    row.ChangedAt = clock.GetUtcNow();
                    row.ChangedBy = Me(user);
                    await db.SaveChangesAsync(ct);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization(create);
    }

    // ------------------------------------------------------------------ assigning and results
    private static void MapAssignmentAndResults(WebApplication app, string create)
    {
        app.MapPost("/api/trainings/{id:guid}/assign", async (Guid id, AssignTrainingRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TrainingService service, CancellationToken ct) =>
            {
                var course = await MaintainedAsync(id, user, access, db, ct);
                var chosen = (request.EmployeeIds ?? []).Distinct().ToList();
                var storeIds = (request.StoreIds ?? []).Distinct().ToList();
                if ((chosen.Count == 0 && storeIds.Count == 0) || chosen.Count > 500)
                {
                    throw ApiException.Validation("employeeIds", "Bitte 1 bis 500 Personen wählen.");
                }

                if (!course.IsActive)
                {
                    throw ApiException.Conflict("Die Schulung ist nicht aktiv.");
                }

                if (!TrainingRules.HasContent(course.HasDocument, course.QuestionsPerRun))
                {
                    throw ApiException.Conflict("Die Schulung hat weder eine Unterlage noch Fragen. Bitte zuerst eine PDF-Datei hochladen oder Fragen einstellen.");
                }

                var ids = chosen.Concat(await StoreAssignment.MembersAsync(db, storeIds, service.Today, ct)).Distinct().ToList();
                if (ids.Count == 0)
                {
                    throw ApiException.Validation("storeIds", "Dieser Filiale ist keine Person als Hauptfiliale zugeordnet.");
                }

                var created = await service.AssignAsync(course, ids, QuizAssignmentReason.Manual, Me(user), ct);
                await db.SaveChangesAsync(ct);
                return Answer.Ok(new TrainingAssignResultDto(created.Count, ids.Count - created.Count));
            })
            .RequireAuthorization(create);

        app.MapGet("/api/trainings/{id:guid}/participants", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TrainingService service, CancellationToken ct) =>
            {
                var course = await MaintainedAsync(id, user, access, db, ct);
                return Answer.Ok(await ParticipantsAsync(course, db, service.Today, ct));
            })
            .RequireAuthorization(create);

        // The drawn signature of a participant: only the team that maintains the training (anybody else: not found).
        app.MapGet("/api/trainings/{id:guid}/participants/{assignmentId:guid}/signature", async (Guid id, Guid assignmentId, ClaimsPrincipal user, ReportAccess access, HttpContext http, PortalDbContext db, CancellationToken ct) =>
            {
                await MaintainedAsync(id, user, access, db, ct);
                var signature = await db.TrainingSignatures.AsNoTracking().Where(s => s.CourseId == id && s.AssignmentId == assignmentId).OrderByDescending(s => s.SignedAt).FirstOrDefaultAsync(ct)
                    ?? throw ApiException.NotFound("Es gibt keine Unterschrift.");
                http.Response.Headers.XContentTypeOptions = "nosniff";
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.File(signature.Png, "image/png");
            })
            .RequireAuthorization(create);

        // The proof as a file: who did the training and when (opens in Excel; cells that look like formulas are defused).
        app.MapGet("/api/trainings/{id:guid}/participants.csv", async (Guid id, ClaimsPrincipal user, ReportAccess access, HttpContext http, PortalDbContext db, TrainingService service, CancellationToken ct) =>
            {
                var course = await ReadableAsync(id, user, access, db, ct);
                var rows = await ParticipantsAsync(course, db, service.Today, ct);
                var text = new StringBuilder("Name;Personalnummer;Zugewiesen am;Fällig am;Stand;Gelesen am;Unterschrieben am;Erledigt am;Ergebnis\r\n");
                foreach (var p in rows)
                {
                    text.Append(string.Join(';', Cell(p.Name), Cell(p.PersonnelNumber), Cell(Day(p.AssignedAt)), Cell(p.DueOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)), Cell(StateText(p.State)), Cell(Day(p.ReadAt)), Cell(Day(p.SignedAt)), Cell(Day(p.CompletedAt)),
                        Cell(p.LastAsked is { } asked ? $"{p.LastCorrect}/{asked}" : string.Empty))).Append("\r\n");
                }

                var fileName = $"{FileSafe(course.Name)}-nachweis.csv";
                http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = fileName, FileName = fileName }.ToString();
                http.Response.Headers.CacheControl = "private, no-store";
                return Results.File([.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())], "text/csv; charset=utf-8");
            })
            .RequireAuthorization();
    }

    // ------------------------------------------------------------------ taking
    private static void MapTaking(WebApplication app, string take)
    {
        app.MapGet("/api/trainings/me", async (ClaimsPrincipal user, PortalDbContext db, TrainingService service, CancellationToken ct) =>
            {
                var me = Me(user);
                var today = service.Today;
                var assignments = await db.TrainingAssignments.AsNoTracking().Where(a => a.EmployeeId == me).ToListAsync(ct);
                var courseIds = assignments.Select(a => a.CourseId).Distinct().ToList();
                var courses = await db.TrainingCourses.AsNoTracking().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
                var runs = await db.TrainingRuns.AsNoTracking().Where(r => r.EmployeeId == me).Select(r => new { r.Id, r.AssignmentId, r.StartedAt, r.SubmittedAt, r.Correct, r.Asked, r.Passed }).ToListAsync(ct);
                var result = new List<MyTrainingDto>();
                foreach (var a in assignments)
                {
                    var course = courses[a.CourseId];
                    if (!course.IsActive && a.State == QuizAssignmentState.Open)
                    {
                        continue; // taken out of use: nothing to do any more
                    }

                    var own = runs.Where(r => r.AssignmentId == a.Id).OrderByDescending(r => r.StartedAt).ToList();
                    var last = own.FirstOrDefault(r => r.SubmittedAt is not null);
                    var needsReading = TrainingRules.NeedsReading(course.HasDocument, course.DocumentVersion, a.ReadVersion);
                    var step = TrainingRules.StepOf(course.HasDocument, course.DocumentVersion, a.ReadVersion, course.QuestionsPerRun, a.State);
                    result.Add(new MyTrainingDto(
                        a.Id, course.Id, course.Name, course.Description, a.DueOn, a.State == QuizAssignmentState.Passed ? "done" : "open", a.State == QuizAssignmentState.Open && a.DueOn < today,
                        a.Reason.ToString().ToLowerInvariant(), course.HasDocument, course.DocumentName, a.State == QuizAssignmentState.Open && needsReading, a.ReadAt, course.QuestionsPerRun > 0,
                        course.QuestionsPerRun, course.PassThreshold, step.ToString().ToLowerInvariant(), a.CompletedAt, own.FirstOrDefault(r => r.SubmittedAt is null)?.Id, last?.Correct, last?.Asked, last?.Passed, course.RequiresSignature));
                }

                return Answer.Ok(result.OrderBy(r => r.State == "done").ThenBy(r => r.DueOn).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));
            })
            .RequireAuthorization(take);

        app.MapPost("/api/trainings/assignments/{id:guid}/read", async (Guid id, ReadTrainingRequest? request, ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var (assignment, course) = await OwnOpenAsync(id, user, db, ct);
                if (!course.HasDocument)
                {
                    throw ApiException.Conflict("Diese Schulung hat keine Unterlage zum Lesen.");
                }

                var now = clock.GetUtcNow();
                if (course.RequiresSignature)
                {
                    var png = TrainingSignatureRules.TryRead(request?.Signature, out var problem) ?? throw ApiException.Validation("signature", problem!);
                    db.TrainingSignatures.Add(new TrainingSignatureRecord { AssignmentId = assignment.Id, CourseId = course.Id, EmployeeId = assignment.EmployeeId, DocumentVersion = course.DocumentVersion, SignedAt = now, Png = png });
                }

                assignment.ReadAt = now;
                assignment.ReadVersion = course.DocumentVersion;
                if (TrainingRules.CompletesByReading(course.HasDocument, course.QuestionsPerRun))
                {
                    assignment.State = QuizAssignmentState.Passed; // only reading to do: confirmed, done
                    assignment.CompletedAt = now;
                }

                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(take);

        app.MapPost("/api/trainings/assignments/{id:guid}/runs", async (Guid id, ClaimsPrincipal user, PortalDbContext db, IQuizRandom random, TimeProvider clock, CancellationToken ct) =>
            {
                var (assignment, course) = await OwnOpenAsync(id, user, db, ct);
                if (course.QuestionsPerRun < 1)
                {
                    throw ApiException.Conflict("Diese Schulung hat kein Quiz.");
                }

                if (TrainingRules.NeedsReading(course.HasDocument, course.DocumentVersion, assignment.ReadVersion))
                {
                    throw ApiException.Conflict("Bitte zuerst die Unterlage lesen und als gelesen bestätigen.");
                }

                var existing = await db.TrainingRuns.FirstOrDefaultAsync(r => r.AssignmentId == id && r.SubmittedAt == null, ct);
                if (existing is not null)
                {
                    return Answer.Ok(ToRunDto(existing, course.Name));
                }

                var pool = await db.TrainingQuestions.AsNoTracking().Include(q => q.Options).Where(q => q.CourseId == course.Id && q.IsActive).ToListAsync(ct);
                pool = [.. pool.Where(q => q.Options.Count >= QuizLimits.MinOptions)];
                if (pool.Count < course.QuestionsPerRun)
                {
                    throw ApiException.Conflict("Die Schulung hat im Moment nicht genug Fragen. Bitte wende dich an die Verantwortlichen.");
                }

                // rotation: what the person saw most recently is out, what they saw long ago (or never) counts more
                var me = Me(user);
                var before = (await db.TrainingRuns.AsNoTracking().Where(r => r.EmployeeId == me && r.CourseId == course.Id && r.SubmittedAt != null).OrderByDescending(r => r.StartedAt).Select(r => r.Snapshot).ToListAsync(ct))
                    .Select(s => JsonSerializer.Deserialize<List<TrainingSnapshotQuestion>>(s, Json)!.Select(q => q.QuestionId).ToHashSet()).ToList();
                var candidates = pool.Select(q =>
                {
                    var index = before.FindIndex(ids => ids.Contains(q.Id));
                    return new DrawCandidate(q.Id, index < 0 ? null : index);
                }).ToList();
                var drawn = QuizDrawing.Draw(candidates, before.FirstOrDefault() ?? [], course.QuestionsPerRun, random);
                var snapshot = drawn.Select(qid => pool.First(q => q.Id == qid)).Select(q => new TrainingSnapshotQuestion
                {
                    QuestionId = q.Id,
                    Text = q.Text,
                    Kind = q.Kind,
                    Grade = QuizGrade.Pending,
                    Options = [.. QuizDrawing.Shuffle(q.Options, random).Select(o => new TrainingSnapshotOption { Id = o.Id, Text = o.Text, Correct = o.IsCorrect })],
                }).ToList();
                var run = new TrainingRunRecord
                {
                    AssignmentId = id, CourseId = course.Id, EmployeeId = me, StartedAt = clock.GetUtcNow(), Asked = snapshot.Count, Threshold = course.PassThreshold,
                    Snapshot = JsonSerializer.Serialize(snapshot, Json),
                };
                db.TrainingRuns.Add(run);
                await db.SaveChangesAsync(ct);
                return Answer.Created(ToRunDto(run, course.Name));
            })
            .RequireAuthorization(take);

        app.MapGet("/api/trainings/runs/{id:guid}", async (Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
            {
                var (run, name) = await OwnRunAsync(id, user, db, ct);
                return Answer.Ok(ToRunDto(run, name));
            })
            .RequireAuthorization(take);

        app.MapPut("/api/trainings/runs/{id:guid}", async (Guid id, SaveTrainingAnswersRequest request, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
            {
                var (run, name) = await OwnRunAsync(id, user, db, ct);
                if (run.SubmittedAt is not null)
                {
                    throw ApiException.Conflict("Das Quiz ist schon abgegeben.");
                }

                var questions = Read(run);
                foreach (var answer in request.Answers ?? [])
                {
                    var question = questions.FirstOrDefault(q => q.QuestionId == answer.QuestionId) ?? throw ApiException.Validation("answers", "Eine Frage gehört nicht zu diesem Quiz.");
                    var chosen = (answer.OptionIds ?? []).Distinct().ToList();
                    if (chosen.Any(c => question.Options.All(o => o.Id != c)))
                    {
                        throw ApiException.Validation("answers", "Eine Antwort gehört nicht zur Frage.");
                    }

                    if (question.Kind == QuizQuestionKind.SingleChoice && chosen.Count > 1)
                    {
                        throw ApiException.Validation("answers", "Bei Einzelauswahl ist nur eine Antwort möglich.");
                    }

                    foreach (var option in question.Options)
                    {
                        option.Selected = chosen.Contains(option.Id);
                    }
                }

                run.Snapshot = JsonSerializer.Serialize(questions, Json);
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToRunDto(run, name));
            })
            .RequireAuthorization(take);

        app.MapPost("/api/trainings/runs/{id:guid}/submit", async (Guid id, ClaimsPrincipal user, PortalDbContext db, TrainingService service, TimeProvider clock, CancellationToken ct) =>
            {
                var (run, name) = await OwnRunAsync(id, user, db, ct);
                if (run.SubmittedAt is not null)
                {
                    throw ApiException.Conflict("Das Quiz ist schon abgegeben.");
                }

                var questions = Read(run);
                foreach (var q in questions)
                {
                    q.Grade = QuizGrading.Grade(q.Options.Where(o => o.Correct).Select(o => o.Id).ToHashSet(), q.Options.Where(o => o.Selected).Select(o => o.Id).ToHashSet());
                }

                var now = clock.GetUtcNow();
                run.Snapshot = JsonSerializer.Serialize(questions, Json);
                run.SubmittedAt = now;
                run.Correct = questions.Count(q => q.Grade == QuizGrade.Correct);
                run.Passed = run.Correct >= run.Threshold;
                var assignment = await db.TrainingAssignments.FirstAsync(a => a.Id == run.AssignmentId, ct);
                if (run.Passed == true)
                {
                    assignment.State = QuizAssignmentState.Passed;
                    assignment.CompletedAt = now;
                }
                else
                {
                    var days = await db.TrainingCourses.AsNoTracking().Where(c => c.Id == run.CourseId).Select(c => c.DueDays).FirstAsync(ct);
                    assignment.DueOn = service.Today.AddDays(days); // failed: a new deadline to try again
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToRunDto(run, name));
            })
            .RequireAuthorization(take);
    }

    // ------------------------------------------------------------------ helpers
    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static bool Creates(ClaimsPrincipal user, ReportAccess access) => access.ReachOf(user, PortalPrivileges.TrainingCreate) is not null;

    private static bool ManagesAll(ClaimsPrincipal user, ReportAccess access) => access.ReachOf(user, PortalPrivileges.TrainingManageAll) is not null;

    private static async Task<IReadOnlySet<string>> RolesOfAsync(Guid me, PortalDbContext db, CancellationToken ct) =>
        (await db.PersonRoles.AsNoTracking().FirstOrDefaultAsync(r => r.EmployeeId == me, ct))?.Roles.ToHashSet(StringComparer.Ordinal) ?? [];

    /// <summary>Whether the person may name the role as the responsible one: it is one of their own (the administration: any role that exists).</summary>
    private static async Task<bool> CanUseRoleAsync(string role, Guid me, bool all, PortalDbContext db, CancellationToken ct) =>
        all ? (await db.PersonRoles.AsNoTracking().ToListAsync(ct)).Any(r => r.Roles.Contains(role, StringComparer.Ordinal)) : (await RolesOfAsync(me, db, ct)).Contains(role);

    /// <summary>The team of a training: the people with the responsible role who may create trainings, and the administration.</summary>
    private static async Task<bool> MaintainsAsync(TrainingCourseRecord course, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
        Creates(user, access) && (ManagesAll(user, access) || (await RolesOfAsync(Me(user), db, ct)).Contains(course.OwnerRole));

    private static bool CanReadResults(ClaimsPrincipal user, ReportAccess access) => access.ReachOf(user, PortalPrivileges.TrainingReadResults) is not null;

    /// <summary>The training if the person may read its results: the team that maintains it, or a holder of the statistic privilege for the trainings of their roles (all with the administration).</summary>
    private static async Task<TrainingCourseRecord> ReadableAsync(Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        var row = await db.TrainingCourses.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound();
        if (await MaintainsAsync(row, user, access, db, ct) || (CanReadResults(user, access) && (ManagesAll(user, access) || (await RolesOfAsync(Me(user), db, ct)).Contains(row.OwnerRole))))
        {
            return row;
        }

        throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
    }

    /// <summary>The training if the person maintains it: unknown = 404, known but not theirs = 403.</summary>
    private static async Task<TrainingCourseRecord> MaintainedAsync(Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        var row = await db.TrainingCourses.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound();
        if (!await MaintainsAsync(row, user, access, db, ct))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
        }

        return row;
    }

    private static IEnumerable<QuizProblem> Problems(SaveTrainingRequest request, int perRun, int threshold, int activeQuestions) =>
        TrainingRules.ValidateCourse(request.Name, request.Description, request.OwnerRole, request.RefreshMonths ?? 0, request.DueDays ?? 14)
            .Concat(TrainingRules.ValidateSettings(perRun, threshold, activeQuestions));

    private static void ThrowIfProblems(IReadOnlyList<QuizProblem> problems)
    {
        if (problems.Count > 0)
        {
            throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
        }
    }

    private static async Task EnsureCanTakeOutAsync(PortalDbContext db, TrainingCourseRecord course, CancellationToken ct)
    {
        var active = await db.TrainingQuestions.CountAsync(q => q.CourseId == course.Id && q.IsActive, ct);
        if (!QuizSegmentRules.CanTakeOutOneQuestion(active, course.QuestionsPerRun))
        {
            throw ApiException.Conflict($"Pro Durchlauf werden {course.QuestionsPerRun} Fragen gestellt, es müssen mindestens so viele aktiv bleiben. Bitte zuerst die Zahl der Fragen verringern oder eine neue Frage anlegen.");
        }
    }

    private static QuizQuestionKind Check(SaveTrainingQuestionRequest request)
    {
        var kind = request.Kind?.Trim().ToLowerInvariant() switch
        {
            "singlechoice" => QuizQuestionKind.SingleChoice,
            "multiplechoice" => QuizQuestionKind.MultipleChoice,
            _ => QuizQuestionKind.Unknown,
        };
        ThrowIfProblems(QuizQuestionRules.Validate(kind, request.Text, request.Options?.Select(o => new QuizOptionInput(o.Text ?? string.Empty, o.Correct)).ToList()));
        return kind;
    }

    private static List<TrainingOptionRecord> Options(Guid questionId, List<TrainingOptionRequest> options) =>
        [.. options.Select((o, i) => new TrainingOptionRecord { QuestionId = questionId, Text = o.Text!.Trim(), IsCorrect = o.Correct, Position = i })];

    private static TrainingQuestionDto ToDto(TrainingQuestionRecord q) => new(
        q.Id, q.Text, q.Kind.ToString().ToLowerInvariant(), q.IsActive, q.ChangedAt, [.. q.Options.OrderBy(o => o.Position).Select(o => new TrainingOptionDto(o.Id, o.Text, o.IsCorrect))]);

    private static async Task<List<TrainingCourseDto>> ToDtosAsync(IReadOnlyList<TrainingCourseRecord> courses, PortalDbContext db, DateOnly today, CancellationToken ct)
    {
        var ids = courses.Select(c => c.Id).ToList();
        var questions = (await db.TrainingQuestions.AsNoTracking().Where(q => ids.Contains(q.CourseId)).Select(q => new { q.CourseId, q.IsActive }).ToListAsync(ct)).ToLookup(q => q.CourseId);
        var assignments = (await db.TrainingAssignments.AsNoTracking().Where(a => ids.Contains(a.CourseId)).Select(a => new { a.CourseId, a.State, a.DueOn }).ToListAsync(ct)).ToLookup(a => a.CourseId);
        return [.. courses.Select(c =>
        {
            var own = assignments[c.Id].ToList();
            var active = questions[c.Id].Count(q => q.IsActive);
            return new TrainingCourseDto(
                c.Id, c.Name, c.Description, c.OwnerRole, c.IsActive, c.QuestionsPerRun, c.PassThreshold, c.RefreshMonths, c.DueDays, c.AssignOnHire, c.HasDocument, c.DocumentName, c.DocumentLength,
                active, questions[c.Id].Count(), QuizSegmentRules.BankIsSmall(active, c.QuestionsPerRun), TrainingRules.HasContent(c.HasDocument, c.QuestionsPerRun),
                new TrainingParticipantsDto(own.Count, own.Count(a => a.State == QuizAssignmentState.Open), own.Count(a => a.State == QuizAssignmentState.Open && a.DueOn < today), own.Count(a => a.State == QuizAssignmentState.Passed)),
                c.RequiresSignature);
        })];
    }

    private static async Task<List<TrainingParticipantDto>> ParticipantsAsync(TrainingCourseRecord course, PortalDbContext db, DateOnly today, CancellationToken ct)
    {
        var assignments = await db.TrainingAssignments.AsNoTracking().Where(a => a.CourseId == course.Id).ToListAsync(ct);
        var ids = assignments.Select(a => a.EmployeeId).Distinct().ToList();
        var people = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, ct);
        var signed = (await db.TrainingSignatures.AsNoTracking().Where(s => s.CourseId == course.Id).Select(s => new { s.AssignmentId, s.SignedAt }).ToListAsync(ct))
            .GroupBy(s => s.AssignmentId).ToDictionary(g => g.Key, g => g.Max(s => s.SignedAt));
        var runs = (await db.TrainingRuns.AsNoTracking().Where(r => r.CourseId == course.Id && r.SubmittedAt != null).Select(r => new { r.AssignmentId, r.StartedAt, r.Correct, r.Asked }).ToListAsync(ct)).ToLookup(r => r.AssignmentId);
        return [.. assignments.Select(a =>
        {
            var last = runs[a.Id].OrderByDescending(r => r.StartedAt).FirstOrDefault();
            people.TryGetValue(a.EmployeeId, out var person);
            var state = a.State == QuizAssignmentState.Passed ? "done" : a.DueOn < today ? "overdue" : TrainingRules.NeedsReading(course.HasDocument, course.DocumentVersion, a.ReadVersion) ? "open" : "read";
            return new TrainingParticipantDto(a.Id, a.EmployeeId, person?.Name ?? string.Empty, person?.PersonnelNumber ?? string.Empty, a.Reason.ToString().ToLowerInvariant(), a.CreatedAt, a.DueOn, state, a.ReadAt, a.CompletedAt, last?.Correct, last?.Asked, signed.TryGetValue(a.Id, out var signedAt) ? signedAt : null);
        }).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.DueOn)];
    }

    private static string StateText(string state) => state switch
    {
        "done" => "erledigt",
        "overdue" => "überfällig",
        "read" => "gelesen, Quiz offen",
        _ => "offen",
    };

    private static string Day(DateTimeOffset? moment) => moment is { } m ? m.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>One cell of the CSV: quoted when needed, and a text that Excel would run as a formula gets a quote in front.</summary>
    private static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }

        return text.Contains(';', StringComparison.Ordinal) || text.Contains('"', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal)
            ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : text;
    }

    private static string FileSafe(string name)
    {
        var cleaned = new string([.. name.Select(c => char.IsLetterOrDigit(c) ? c : '-')]).Trim('-');
        return cleaned.Length == 0 ? "schulung" : cleaned;
    }

    private static string EscapeLike(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static async Task<(TrainingAssignmentRecord Assignment, TrainingCourseRecord Course)> OwnOpenAsync(Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct)
    {
        var me = Me(user);
        var assignment = await db.TrainingAssignments.FirstOrDefaultAsync(a => a.Id == id && a.EmployeeId == me, ct) ?? throw ApiException.NotFound();
        var course = await db.TrainingCourses.AsNoTracking().FirstAsync(c => c.Id == assignment.CourseId, ct);
        if (assignment.State != QuizAssignmentState.Open || !course.IsActive)
        {
            throw ApiException.Conflict("Diese Schulung ist erledigt oder nicht mehr aktiv.");
        }

        return (assignment, course);
    }

    private static async Task<(TrainingRunRecord Run, string CourseName)> OwnRunAsync(Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct)
    {
        var me = Me(user);
        var run = await db.TrainingRuns.FirstOrDefaultAsync(r => r.Id == id && r.EmployeeId == me, ct) ?? throw ApiException.NotFound();
        var name = await db.TrainingCourses.AsNoTracking().Where(c => c.Id == run.CourseId).Select(c => c.Name).FirstAsync(ct);
        return (run, name);
    }

    private static List<TrainingSnapshotQuestion> Read(TrainingRunRecord run) => JsonSerializer.Deserialize<List<TrainingSnapshotQuestion>>(run.Snapshot, Json)!;

    /// <summary>The run as the person sees it: no solution while it is open, with the solution and the grade after the submission.</summary>
    private static TrainingRunDto ToRunDto(TrainingRunRecord run, string courseName)
    {
        var submitted = run.SubmittedAt is not null;
        return new TrainingRunDto(
            run.Id, run.AssignmentId, courseName, run.Asked, run.Threshold, run.StartedAt, run.SubmittedAt, run.Correct, run.Passed,
            [.. Read(run).Select(q => new TrainingRunQuestionDto(
                q.QuestionId, q.Text, q.Kind.ToString().ToLowerInvariant(), submitted ? q.Grade.ToString().ToLowerInvariant() : null,
                [.. q.Options.Select(o => new TrainingRunOptionDto(o.Id, o.Text, o.Selected, submitted ? o.Correct : null))]))]);
    }
}
