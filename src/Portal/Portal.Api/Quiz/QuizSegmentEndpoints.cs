using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Quiz;
using Shared.Authorization;

namespace Portal.Api.Quiz;

public sealed record QuizSegmentDto(
    Guid Id, string Key, string Name, bool IsActive, int QuestionsPerRun, int PassThreshold, int ActiveQuestions, int TotalQuestions, bool NotSetUp, bool BankIsSmall);

public sealed record QuizOptionDto(Guid Id, string Text, bool Correct);

public sealed record QuizQuestionDto(Guid Id, string Text, string Kind, bool IsActive, DateTimeOffset ChangedAt, IReadOnlyList<QuizOptionDto> Options);

public sealed record CreateQuizSegmentRequest(string? Key, string? Name);

public sealed record UpdateQuizSegmentRequest(string? Name, bool? IsActive);

public sealed record QuizSettingsRequest(int? QuestionsPerRun, int? PassThreshold);

public sealed record QuizOptionRequest(string? Text, bool Correct);

/// <summary>A question; <c>IsActive</c> left out keeps the state (a new question is active).</summary>
public sealed record SaveQuizQuestionRequest(string? Text, string? Kind, bool? IsActive, List<QuizOptionRequest>? Options);

/// <summary>
/// Segments and questions of the quiz (decision 51, step 1). The administration (<c>quiz:manage-settings</c>) creates and renames segments; the team of a
/// segment (<c>quiz-&lt;segment&gt;:manage</c>, one privilege per segment, registered with Access) maintains its own questions and settings and nobody
/// else's. Questions are never deleted, only taken out; n never exceeds the active questions. Correct answers are visible only here (to the team).
/// </summary>
public static class QuizSegmentEndpoints
{
    public static WebApplication MapQuizSegmentEndpoints(this WebApplication app)
    {
        var settings = AppPolicies.Privilege(PortalPrivileges.QuizManageSettings);

        app.MapGet("/api/quiz/segments", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var all = access.ReachOf(user, PortalPrivileges.QuizManageSettings) is not null;
                var segments = await db.QuizSegments.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
                var visible = segments.Where(s => all || Can(user, access, s.Key)).ToList();
                var counts = await CountsAsync(db, ct);
                return Answer.Ok(visible.Select(s => ToDto(s, counts)));
            })
            .RequireAuthorization();

        app.MapPost("/api/quiz/segments", async (CreateQuizSegmentRequest request, PortalDbContext db, IQuizCatalog catalog, TimeProvider clock, CancellationToken ct) =>
            {
                var validator = new Validator();
                var key = request.Key?.Trim();
                if (!QuizSegmentRules.IsValidKey(key))
                {
                    validator.Add("key", "Der Schlüssel besteht aus 2 bis 30 Kleinbuchstaben, Ziffern oder Bindestrichen (zum Beispiel „vertrieb“).");
                }

                validator.RequiredText("name", request.Name, QuizLimits.MaxSegmentName);
                validator.ThrowIfInvalid();
                if (await db.QuizSegments.AnyAsync(s => s.Key == key, ct))
                {
                    throw ApiException.Conflict("Ein Segment mit diesem Schlüssel gibt es schon.");
                }

                var row = new QuizSegmentRecord { Key = key!, Name = request.Name!.Trim(), CreatedAt = clock.GetUtcNow() };
                db.QuizSegments.Add(row);
                await db.SaveChangesAsync(ct);
                await catalog.RefreshAsync(ct); // Access learns the privilege of the new segment
                return Answer.Created(ToDto(row, new Counts()));
            })
            .RequireAuthorization(settings);

        app.MapPut("/api/quiz/segments/{key}", async (string key, UpdateQuizSegmentRequest request, PortalDbContext db, IQuizCatalog catalog, CancellationToken ct) =>
            {
                var validator = new Validator();
                validator.RequiredText("name", request.Name, QuizLimits.MaxSegmentName);
                validator.ThrowIfInvalid();
                var row = await db.QuizSegments.FirstOrDefaultAsync(s => s.Key == key, ct) ?? throw ApiException.NotFound();
                var renamed = row.Name != request.Name!.Trim();
                row.Name = request.Name.Trim();
                row.IsActive = request.IsActive ?? row.IsActive;
                await db.SaveChangesAsync(ct);
                if (renamed)
                {
                    await catalog.RefreshAsync(ct);
                }

                return Answer.Ok(ToDto(row, await CountsAsync(db, ct)));
            })
            .RequireAuthorization(settings);

        app.MapPut("/api/quiz/segments/{key}/settings", async (string key, QuizSettingsRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await OwnSegmentAsync(key, user, access, db, ct);
                var active = await db.QuizQuestions.CountAsync(q => q.SegmentId == row.Id && q.IsActive, ct);
                var perRun = request.QuestionsPerRun ?? 0;
                var threshold = request.PassThreshold ?? 0;
                ThrowIfProblems(QuizSegmentRules.ValidateSettings(perRun, threshold, active));
                row.QuestionsPerRun = perRun;
                row.PassThreshold = threshold;
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row, await CountsAsync(db, ct)));
            })
            .RequireAuthorization();

        app.MapGet("/api/quiz/segments/{key}/questions", async (string key, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await OwnSegmentAsync(key, user, access, db, ct);
                var questions = await db.QuizQuestions.AsNoTracking().Include(q => q.Options).Where(q => q.SegmentId == row.Id).OrderBy(q => q.CreatedAt).ThenBy(q => q.Id).ToListAsync(ct);
                return Answer.Ok(questions.Select(ToDto));
            })
            .RequireAuthorization();

        app.MapPost("/api/quiz/segments/{key}/questions", async (string key, SaveQuizQuestionRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var segment = await OwnSegmentAsync(key, user, access, db, ct);
                var kind = Check(request);
                var now = clock.GetUtcNow();
                var row = new QuizQuestionRecord { SegmentId = segment.Id, Text = request.Text!.Trim(), Kind = kind, IsActive = request.IsActive ?? true, CreatedAt = now, ChangedAt = now, ChangedBy = Me(user) };
                row.Options = Options(row.Id, request.Options!);
                db.QuizQuestions.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created(ToDto(row));
            })
            .RequireAuthorization();

        app.MapPut("/api/quiz/segments/{key}/questions/{id:guid}", async (string key, Guid id, SaveQuizQuestionRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var segment = await OwnSegmentAsync(key, user, access, db, ct);
                var row = await db.QuizQuestions.Include(q => q.Options).FirstOrDefaultAsync(q => q.Id == id && q.SegmentId == segment.Id, ct) ?? throw ApiException.NotFound();
                var kind = Check(request);
                var active = request.IsActive ?? row.IsActive;
                if (row.IsActive && !active)
                {
                    await EnsureCanTakeOutAsync(db, segment, ct);
                }

                row.Text = request.Text!.Trim();
                row.Kind = kind;
                row.IsActive = active;
                row.ChangedAt = clock.GetUtcNow();
                row.ChangedBy = Me(user);
                db.QuizOptions.RemoveRange(row.Options);
                row.Options = Options(row.Id, request.Options!);
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization();

        // "Löschen" takes the question out; it stays for the record (results of the past) and can come back.
        app.MapDelete("/api/quiz/segments/{key}/questions/{id:guid}", async (string key, Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var segment = await OwnSegmentAsync(key, user, access, db, ct);
                var row = await db.QuizQuestions.FirstOrDefaultAsync(q => q.Id == id && q.SegmentId == segment.Id, ct) ?? throw ApiException.NotFound();
                if (row.IsActive)
                {
                    await EnsureCanTakeOutAsync(db, segment, ct);
                    row.IsActive = false;
                    row.ChangedAt = clock.GetUtcNow();
                    row.ChangedBy = Me(user);
                    await db.SaveChangesAsync(ct);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization();

        return app;
    }

    private static bool Can(ClaimsPrincipal user, ReportAccess access, string segmentKey) =>
        access.ReachOf(user, QuizSegmentRules.ManagePrivilege(segmentKey)) is not null;

    /// <summary>The segment, if the person maintains it: unknown = 404, known but not theirs = 403.</summary>
    internal static async Task<QuizSegmentRecord> OwnSegmentAsync(string key, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct)
    {
        var row = await db.QuizSegments.FirstOrDefaultAsync(s => s.Key == key, ct) ?? throw ApiException.NotFound();
        if (!Can(user, access, key))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
        }

        return row;
    }

    private static async Task EnsureCanTakeOutAsync(PortalDbContext db, QuizSegmentRecord segment, CancellationToken ct)
    {
        var active = await db.QuizQuestions.CountAsync(q => q.SegmentId == segment.Id && q.IsActive, ct);
        if (!QuizSegmentRules.CanTakeOutOneQuestion(active, segment.QuestionsPerRun))
        {
            throw ApiException.Conflict($"Pro Durchlauf werden {segment.QuestionsPerRun} Fragen gestellt, es müssen mindestens so viele aktiv bleiben. Bitte zuerst die Zahl der Fragen verringern oder eine neue Frage anlegen.");
        }
    }

    private static QuizQuestionKind Check(SaveQuizQuestionRequest request)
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

    private static void ThrowIfProblems(IReadOnlyList<QuizProblem> problems)
    {
        if (problems.Count > 0)
        {
            throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
        }
    }

    private static List<QuizOptionRecord> Options(Guid questionId, List<QuizOptionRequest> options) =>
        [.. options.Select((o, i) => new QuizOptionRecord { QuestionId = questionId, Text = o.Text!.Trim(), IsCorrect = o.Correct, Position = i })];

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private sealed class Counts
    {
        public Dictionary<Guid, (int Active, int Total)> BySegment { get; } = [];
    }

    private static async Task<Counts> CountsAsync(PortalDbContext db, CancellationToken ct)
    {
        var rows = await db.QuizQuestions.AsNoTracking().GroupBy(q => q.SegmentId)
            .Select(g => new { g.Key, Active = g.Count(q => q.IsActive), Total = g.Count() }).ToListAsync(ct);
        var counts = new Counts();
        foreach (var r in rows)
        {
            counts.BySegment[r.Key] = (r.Active, r.Total);
        }

        return counts;
    }

    private static QuizSegmentDto ToDto(QuizSegmentRecord s, Counts counts)
    {
        var (active, total) = counts.BySegment.GetValueOrDefault(s.Id);
        return new QuizSegmentDto(s.Id, s.Key, s.Name, s.IsActive, s.QuestionsPerRun, s.PassThreshold, active, total, s.QuestionsPerRun == 0, QuizSegmentRules.BankIsSmall(active, s.QuestionsPerRun));
    }

    private static QuizQuestionDto ToDto(QuizQuestionRecord q) => new(
        q.Id, q.Text, q.Kind.ToString().ToLowerInvariant(), q.IsActive, q.ChangedAt,
        [.. q.Options.OrderBy(o => o.Position).Select(o => new QuizOptionDto(o.Id, o.Text, o.IsCorrect))]);
}
