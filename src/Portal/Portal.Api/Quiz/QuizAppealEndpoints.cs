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

public sealed record AppealQuizQuestionRequest(string? Reason);

public sealed record DecideQuizAppealRequest(bool? Accept, string? Reason);

public sealed record QuizAppealOptionDto(string Text, bool Correct, bool Selected);

/// <summary>An appeal as the team of the segment sees it: the question as it was asked, the choice of the person, their reason.</summary>
public sealed record QuizAppealDto(
    Guid Id, string State, string QuestionText, string Kind, string Reason, string PersonName, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt, string? DecisionReason,
    IReadOnlyList<QuizAppealOptionDto> Options);

/// <summary>
/// Appeals (decision 51, step 4). The person appeals against a question they got wrong, within the appeal period, once, with a reason: the question counts as
/// "zu prüfen" (neither right nor wrong) until the team of the segment (<c>quiz-&lt;segment&gt;:manage</c>) decides: accepted counts as right, rejected (with a
/// reason) as wrong. The results are recalculated; the consequences for the obligation (completion, repetition) follow the final result.
/// TODO(Entscheidung): an accepted appeal could remove the question instead of counting it right; the question goes to the team for rework either way.
/// </summary>
public static class QuizAppealEndpoints
{
    private const int MaxReason = 1000;

    public static WebApplication MapQuizAppealEndpoints(this WebApplication app)
    {
        var take = AppPolicies.Privilege(PortalPrivileges.QuizTake);

        app.MapPost("/api/quiz/runs/{runId:guid}/questions/{questionId:guid}/appeal", async (Guid runId, Guid questionId, AppealQuizQuestionRequest request, ClaimsPrincipal user, PortalDbContext db, QuizNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;
                var run = await db.QuizRuns.Include(r => r.Segments).Include(r => r.Questions).ThenInclude(q => q.Options).AsSplitQuery()
                    .FirstOrDefaultAsync(r => r.Id == runId && r.EmployeeId == me, ct) ?? throw ApiException.NotFound();
                var question = run.Questions.FirstOrDefault(q => q.Id == questionId) ?? throw ApiException.NotFound();
                var validator = new Validator();
                validator.RequiredText("reason", request.Reason, MaxReason);
                validator.ThrowIfInvalid();
                if (run.SubmittedAt is not { } submitted)
                {
                    throw ApiException.Conflict("Das Quiz ist noch nicht abgegeben.");
                }

                var settings = await db.QuizSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new QuizSettingsRecord();
                if (clock.GetUtcNow() > submitted.AddDays(settings.AppealDays))
                {
                    throw ApiException.Conflict($"Der Einspruch ist nur {settings.AppealDays} Tage nach der Abgabe möglich.");
                }

                if (question.Grade != QuizGrade.Wrong)
                {
                    throw ApiException.Conflict("Einspruch ist nur bei einer falsch beantworteten Frage möglich.");
                }

                if (await db.QuizAppeals.AnyAsync(a => a.RunQuestionId == question.Id, ct))
                {
                    throw ApiException.Conflict("Gegen diese Frage wurde schon Einspruch eingelegt.");
                }

                var appeal = new QuizAppealRecord { RunId = run.Id, RunQuestionId = question.Id, SegmentId = question.SegmentId, EmployeeId = me, Reason = request.Reason!.Trim(), CreatedAt = clock.GetUtcNow() };
                db.QuizAppeals.Add(appeal);
                question.Grade = QuizGrade.UnderReview;
                await RecalculateAsync(db, run, clock, ct);
                var segmentKey = await db.QuizSegments.AsNoTracking().Where(s => s.Id == question.SegmentId).Select(s => s.Key).FirstAsync(ct);
                notifier.AppealWasMade(segmentKey, appeal.Id, me);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new QuizResultAppealDto(appeal.Id, "open", appeal.Reason, null));
            })
            .RequireAuthorization(take);

        app.MapGet("/api/quiz/segments/{key}/appeals", async (string key, string? state, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var segment = await QuizSegmentEndpoints.OwnSegmentAsync(key, user, access, db, ct);
                var all = string.Equals(state, "all", StringComparison.OrdinalIgnoreCase);
                var appeals = await db.QuizAppeals.AsNoTracking().Where(a => a.SegmentId == segment.Id && (all || a.State == QuizAppealState.Open)).OrderBy(a => a.CreatedAt).ToListAsync(ct);
                var questions = await QuestionsAsync(db, appeals, ct);
                var names = await db.People.AsNoTracking().Where(p => appeals.Select(a => a.EmployeeId).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                return Answer.Ok(appeals.Select(a => ToDto(a, questions[a.RunQuestionId], names.GetValueOrDefault(a.EmployeeId, string.Empty))));
            })
            .RequireAuthorization();

        app.MapPost("/api/quiz/segments/{key}/appeals/{id:guid}/decide", async (string key, Guid id, DecideQuizAppealRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, QuizNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var segment = await QuizSegmentEndpoints.OwnSegmentAsync(key, user, access, db, ct);
                var appeal = await db.QuizAppeals.FirstOrDefaultAsync(a => a.Id == id && a.SegmentId == segment.Id, ct) ?? throw ApiException.NotFound();
                var validator = new Validator();
                if (request.Accept is null)
                {
                    validator.Add("accept", Validator.Required);
                }
                else if (request.Accept == false && string.IsNullOrWhiteSpace(request.Reason))
                {
                    validator.Add("reason", "Bitte die Ablehnung begründen.");
                }

                validator.MaxLength("reason", request.Reason, MaxReason);
                validator.ThrowIfInvalid();
                if (appeal.State != QuizAppealState.Open)
                {
                    throw ApiException.Conflict("Über diesen Einspruch wurde schon entschieden.");
                }

                var run = await db.QuizRuns.Include(r => r.Segments).Include(r => r.Questions).ThenInclude(q => q.Options).AsSplitQuery().FirstAsync(r => r.Id == appeal.RunId, ct);
                var question = run.Questions.First(q => q.Id == appeal.RunQuestionId);
                var accepted = request.Accept == true;
                appeal.State = accepted ? QuizAppealState.Accepted : QuizAppealState.Rejected;
                appeal.DecidedAt = clock.GetUtcNow();
                appeal.DecidedBy = Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var me) ? me : null;
                appeal.DecisionReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
                question.Grade = accepted ? QuizGrade.Correct : QuizGrade.Wrong; // recalculated: the results follow the grades
                await RecalculateAsync(db, run, clock, ct);
                notifier.AppealWasDecided(appeal.EmployeeId, appeal.Id, appeal.DecidedBy ?? Guid.Empty);
                await QuizRunEndpoints.NotifyFailedSegmentsAsync(db, notifier, run, appeal.DecidedBy ?? Guid.Empty, ct); // a rejected appeal can make a segment failed for good
                await db.SaveChangesAsync(ct);
                var questions = await QuestionsAsync(db, [appeal], ct);
                var name = await db.People.AsNoTracking().Where(p => p.EmployeeId == appeal.EmployeeId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? string.Empty;
                return Answer.Ok(ToDto(appeal, questions[appeal.RunQuestionId], name));
            })
            .RequireAuthorization();

        return app;
    }

    /// <summary>The consequences for the obligation follow the final result, but only of the latest run (an older run does not undo a later one).</summary>
    private static async Task RecalculateAsync(PortalDbContext db, QuizRunRecord run, TimeProvider clock, CancellationToken ct)
    {
        var latest = await db.QuizRuns.AsNoTracking().Where(r => r.AssignmentId == run.AssignmentId && r.SubmittedAt != null).OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).Select(r => r.Id).FirstAsync(ct);
        if (latest != run.Id)
        {
            return;
        }

        var assignment = await db.QuizAssignments.FirstAsync(a => a.Id == run.AssignmentId, ct);
        await QuizRunEndpoints.ApplyFollowUpAsync(db, run, assignment, clock, ct, recalculation: true);
    }

    private static async Task<Dictionary<Guid, QuizRunQuestionRecord>> QuestionsAsync(PortalDbContext db, List<QuizAppealRecord> appeals, CancellationToken ct)
    {
        var ids = appeals.Select(a => a.RunQuestionId).ToList();
        return await db.QuizRunQuestions.AsNoTracking().Include(q => q.Options).Where(q => ids.Contains(q.Id)).ToDictionaryAsync(q => q.Id, ct);
    }

    private static QuizAppealDto ToDto(QuizAppealRecord a, QuizRunQuestionRecord q, string personName) => new(
        a.Id, a.State.ToString().ToLowerInvariant(), q.Text, q.Kind.ToString().ToLowerInvariant(), a.Reason, personName, a.CreatedAt, a.DecidedAt, a.DecisionReason,
        [.. q.Options.OrderBy(o => o.Position).Select(o => new QuizAppealOptionDto(o.Text, o.IsCorrect, o.IsSelected))]);
}
