using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Core;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Quiz;
using Shared.Authorization;

namespace Portal.Api.Quiz;

public sealed record StartQuizRunRequest(Guid? AssignmentId);

public sealed record QuizAnswerRequest(Guid? QuestionId, List<Guid>? OptionIds);

public sealed record SaveQuizAnswersRequest(List<QuizAnswerRequest>? Answers);

/// <summary>An answer as the person sees it while taking the quiz: no solution.</summary>
public sealed record QuizRunOptionDto(Guid Id, string Text, bool Selected);

public sealed record QuizRunQuestionDto(Guid Id, Guid SegmentId, int Position, string Text, string Kind, IReadOnlyList<QuizRunOptionDto> Options);

public sealed record QuizRunSegmentDto(Guid SegmentId, string Name, int Asked);

public sealed record QuizRunDto(
    Guid Id, Guid AssignmentId, DateTimeOffset StartedAt, DateTimeOffset? SubmittedAt, IReadOnlyList<QuizRunSegmentDto> Segments, IReadOnlyList<QuizRunQuestionDto> Questions);

public sealed record QuizResultOptionDto(Guid Id, string Text, bool Correct, bool Selected);

public sealed record QuizResultAppealDto(Guid Id, string State, string Reason, string? DecisionReason);

public sealed record QuizResultQuestionDto(Guid Id, Guid SegmentId, int Position, string Text, string Kind, string Grade, IReadOnlyList<QuizResultOptionDto> Options, QuizResultAppealDto? Appeal = null);

public sealed record QuizResultSegmentDto(Guid SegmentId, string Name, int Asked, int Correct, int Wrong, int UnderReview, int Threshold, string Outcome);

public sealed record QuizScoreDto(int Correct, int Asked);

public sealed record QuizResultDto(
    Guid RunId, DateTimeOffset SubmittedAt, QuizScoreDto Score, IReadOnlyList<QuizResultSegmentDto> Segments, IReadOnlyList<QuizResultQuestionDto> Questions,
    string Decision, IReadOnlyList<Guid> RepeatSegmentIds, DateOnly? NextDueOn);

/// <summary>
/// Taking the quiz (decision 51, step 2). The person starts a run of one of their open assignments: the service draws the questions per segment into a
/// snapshot, the answers come without the solution, are saved on the way and graded in the service on submission. Only the person's own runs are
/// visible (anything else is 404). Results are class 2: they stay in the Portal.
/// </summary>
public static class QuizRunEndpoints
{
    public static WebApplication MapQuizRunEndpoints(this WebApplication app)
    {
        var take = AppPolicies.Privilege(PortalPrivileges.QuizTake);

        app.MapPost("/api/quiz/runs", async (StartQuizRunRequest request, ClaimsPrincipal user, PortalDbContext db, IQuizRandom random, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                if (request.AssignmentId is null)
                {
                    throw ApiException.Validation("assignmentId", Validator.Required);
                }

                var assignment = await db.QuizAssignments.FirstOrDefaultAsync(a => a.Id == request.AssignmentId && a.EmployeeId == me, ct) ?? throw ApiException.NotFound();
                if (assignment.State != QuizAssignmentState.Open)
                {
                    throw ApiException.Conflict("Dieses Quiz ist schon abgeschlossen.");
                }

                var open = await db.QuizRuns.Include(r => r.Segments).Include(r => r.Questions).ThenInclude(q => q.Options)
                    .FirstOrDefaultAsync(r => r.AssignmentId == assignment.Id && r.SubmittedAt == null, ct);
                if (open is not null)
                {
                    return Answer.Ok(ToDto(open)); // resume
                }

                var run = await DrawAsync(db, assignment, random, clock.GetUtcNow(), ct);
                db.QuizRuns.Add(run);
                await db.SaveChangesAsync(ct);
                return Answer.Created(ToDto(run));
            })
            .RequireAuthorization(take);

        app.MapGet("/api/quiz/runs/{id:guid}", async (Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(ToDto(await OwnRunAsync(db, id, user, track: false, ct))))
            .RequireAuthorization(take);

        app.MapPut("/api/quiz/runs/{id:guid}", async (Guid id, SaveQuizAnswersRequest request, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
            {
                var run = await OwnRunAsync(db, id, user, track: true, ct);
                EnsureOpen(run);
                var errors = new List<ApiError>();
                foreach (var answer in request.Answers ?? [])
                {
                    var question = run.Questions.FirstOrDefault(q => q.Id == answer.QuestionId);
                    if (question is null)
                    {
                        errors.Add(new ApiError("answers", "Diese Frage gehört nicht zu diesem Durchlauf."));
                        continue;
                    }

                    var chosen = (answer.OptionIds ?? []).Distinct().ToList();
                    if (chosen.Any(o => question.Options.All(x => x.Id != o)))
                    {
                        errors.Add(new ApiError("answers", "Eine Antwort gehört nicht zu dieser Frage."));
                    }
                    else if (question.Kind == QuizQuestionKind.SingleChoice && chosen.Count > 1)
                    {
                        errors.Add(new ApiError("answers", "Bei dieser Frage ist nur eine Antwort möglich."));
                    }
                    else
                    {
                        foreach (var option in question.Options)
                        {
                            option.IsSelected = chosen.Contains(option.Id);
                        }
                    }
                }

                if (errors.Count > 0)
                {
                    throw ApiException.Validation(errors);
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(run));
            })
            .RequireAuthorization(take);

        app.MapPost("/api/quiz/runs/{id:guid}/submit", async (Guid id, ClaimsPrincipal user, PortalDbContext db, QuizNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var run = await OwnRunAsync(db, id, user, track: true, ct);
                EnsureOpen(run);
                var assignment = await db.QuizAssignments.FirstAsync(a => a.Id == run.AssignmentId, ct);
                foreach (var question in run.Questions)
                {
                    var correct = question.Options.Where(o => o.IsCorrect).Select(o => o.Id).ToHashSet();
                    var selected = question.Options.Where(o => o.IsSelected).Select(o => o.Id).ToHashSet();
                    question.Grade = QuizGrading.Grade(correct, selected); // not answered is wrong
                }

                run.SubmittedAt = clock.GetUtcNow();
                await ApplyFollowUpAsync(db, run, assignment, clock, ct);
                notifier.RunSubmitted(run, assignment);
                await NotifyFailedSegmentsAsync(db, notifier, run, run.EmployeeId, ct);
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToResult(run, assignment, []));
            })
            .RequireAuthorization(take);

        app.MapGet("/api/quiz/runs/{id:guid}/result", async (Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
            {
                var run = await OwnRunAsync(db, id, user, track: false, ct);
                return run.SubmittedAt is null
                    ? throw ApiException.Conflict("Das Quiz ist noch nicht abgegeben, deshalb gibt es noch keine Auswertung.")
                    : Answer.Ok(ToResult(run, await db.QuizAssignments.AsNoTracking().FirstAsync(a => a.Id == run.AssignmentId, ct), await db.QuizAppeals.AsNoTracking().Where(a => a.RunId == run.Id).ToListAsync(ct)));
            })
            .RequireAuthorization(take);

        return app;
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static void EnsureOpen(QuizRunRecord run)
    {
        if (run.SubmittedAt is not null)
        {
            throw ApiException.Conflict("Das Quiz wurde schon abgegeben.");
        }
    }

    private static async Task<QuizRunRecord> OwnRunAsync(PortalDbContext db, Guid id, ClaimsPrincipal user, bool track, CancellationToken ct)
    {
        var me = Me(user);
        var query = db.QuizRuns.Include(r => r.Segments).Include(r => r.Questions).ThenInclude(q => q.Options).AsSplitQuery();
        if (!track)
        {
            query = query.AsNoTracking();
        }

        return await query.FirstOrDefaultAsync(r => r.Id == id && r.EmployeeId == me, ct) ?? throw ApiException.NotFound();
    }

    /// <summary>
    /// Draws the questions of every active, set up segment in the scope of the assignment (rotation: lock of the last run, weight by runs since the question was
    /// seen) and writes the snapshot with the answers in a fresh order.
    /// </summary>
    private static async Task<QuizRunRecord> DrawAsync(PortalDbContext db, QuizAssignmentRecord assignment, IQuizRandom random, DateTimeOffset now, CancellationToken ct)
    {
        var scope = assignment.ScopeSegmentIds;
        var segments = await db.QuizSegments.AsNoTracking().Where(s => s.IsActive && s.QuestionsPerRun > 0 && (scope.Length == 0 || scope.Contains(s.Id))).OrderBy(s => s.Name).ToListAsync(ct);
        var run = new QuizRunRecord { AssignmentId = assignment.Id, EmployeeId = assignment.EmployeeId, StartedAt = now };
        var position = 0;
        foreach (var segment in segments)
        {
            var questions = await db.QuizQuestions.AsNoTracking().Include(q => q.Options).Where(q => q.SegmentId == segment.Id && q.IsActive).ToListAsync(ct);
            if (questions.Count < segment.QuestionsPerRun)
            {
                continue; // the team has not (yet) enough questions: skipped, visible to the administration
            }

            // the earlier runs of the person that contained this segment, newest first: the last one locks its questions, the rest sets the weight
            var earlier = await db.QuizRuns.AsNoTracking().Where(r => r.EmployeeId == assignment.EmployeeId && r.Segments.Any(s => s.SegmentId == segment.Id))
                .OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).Select(r => r.Id).ToListAsync(ct);
            var seen = await db.QuizRunQuestions.AsNoTracking().Where(q => earlier.Contains(q.RunId) && q.SegmentId == segment.Id).Select(q => new { q.RunId, q.QuestionId }).ToListAsync(ct);
            var runsSince = seen.GroupBy(s => s.QuestionId).ToDictionary(g => g.Key, g => g.Min(s => earlier.IndexOf(s.RunId)) + 1);
            var lastRun = earlier.Count == 0 ? [] : seen.Where(s => s.RunId == earlier[0]).Select(s => s.QuestionId).ToHashSet();
            var pool = questions.Select(q => new DrawCandidate(q.Id, runsSince.TryGetValue(q.Id, out var k) ? k : null)).ToList();
            var drawn = QuizDrawing.Draw(pool, lastRun, segment.QuestionsPerRun, random);

            run.Segments.Add(new QuizRunSegmentRecord { RunId = run.Id, SegmentId = segment.Id, SegmentName = segment.Name, Asked = drawn.Count, Threshold = segment.PassThreshold });
            foreach (var id in drawn)
            {
                var question = questions.Single(q => q.Id == id);
                var row = new QuizRunQuestionRecord { RunId = run.Id, SegmentId = segment.Id, QuestionId = question.Id, Position = position++, Text = question.Text, Kind = question.Kind };
                var options = QuizDrawing.Shuffle(question.Options, random);
                for (var i = 0; i < options.Count; i++)
                {
                    row.Options.Add(new QuizRunOptionRecord { RunQuestionId = row.Id, OptionId = options[i].Id, Text = options[i].Text, IsCorrect = options[i].IsCorrect, Position = i });
                }

                run.Questions.Add(row);
            }
        }

        if (run.Questions.Count == 0)
        {
            throw ApiException.Conflict("Im Moment gibt es keine Fragen für dieses Quiz.");
        }

        return run;
    }

    private static QuizRunDto ToDto(QuizRunRecord run) => new(
        run.Id, run.AssignmentId, run.StartedAt, run.SubmittedAt,
        [.. run.Segments.OrderBy(s => s.SegmentName).Select(s => new QuizRunSegmentDto(s.SegmentId, s.SegmentName, s.Asked))],
        [.. run.Questions.OrderBy(q => q.Position).Select(q => new QuizRunQuestionDto(
            q.Id, q.SegmentId, q.Position, q.Text, q.Kind.ToString().ToLowerInvariant(),
            [.. q.Options.OrderBy(o => o.Position).Select(o => new QuizRunOptionDto(o.Id, o.Text, o.IsSelected))]))]);

    /// <summary>The evaluation of a submitted run: total, per segment (counts and outcome) and every question with the choice and the solution.</summary>
    /// <summary>
    /// What a submitted run means for the obligation: all passed = done; one failed segment = only that one again; two or more = everything again, each time
    /// with the repetition deadline counted from today. Still open segments (appeals, step 4) decide nothing yet.
    /// </summary>
    internal static async Task ApplyFollowUpAsync(PortalDbContext db, QuizRunRecord run, QuizAssignmentRecord assignment, TimeProvider clock, CancellationToken ct, bool recalculation = false)
    {
        if (assignment.State == QuizAssignmentState.Passed)
        {
            return; // done already
        }

        var followUp = QuizFollowUp.Decide(Outcomes(run));
        var now = clock.GetUtcNow();
        switch (followUp.Kind)
        {
            case QuizFollowUpKind.Passed:
                assignment.State = QuizAssignmentState.Passed;
                assignment.CompletedAt = now;
                break;
            case QuizFollowUpKind.RepeatSegments or QuizFollowUpKind.RepeatAll:
                var settings = await db.QuizSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new QuizSettingsRecord();
                var scopeChanged = !assignment.ScopeSegmentIds.Order().SequenceEqual(followUp.SegmentIds.Order());
                assignment.ScopeSegmentIds = [.. followUp.SegmentIds];
                if (!recalculation || scopeChanged)
                {
                    assignment.DueOn = DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddDays(settings.RetryDays); // a decision that changes nothing keeps the deadline
                }

                break;
        }
    }

    /// <summary>Tells the team of every segment that was failed for good ("unterpunktet"); the same run and segment is never announced twice.</summary>
    internal static async Task NotifyFailedSegmentsAsync(PortalDbContext db, QuizNotifier notifier, QuizRunRecord run, Guid actor, CancellationToken ct)
    {
        var failed = Outcomes(run).Where(o => o.Outcome == QuizOutcome.Failed).Select(o => o.SegmentId).ToList();
        if (failed.Count == 0)
        {
            return;
        }

        var segments = await db.QuizSegments.AsNoTracking().Where(s => failed.Contains(s.Id)).ToListAsync(ct);
        var person = await db.People.AsNoTracking().Where(p => p.EmployeeId == run.EmployeeId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? string.Empty;
        foreach (var segment in segments)
        {
            notifier.SegmentFailed(segment.Key, segment.Name, person, run.Id, segment.Id, actor);
        }
    }

    private static List<(Guid SegmentId, QuizOutcome Outcome)> Outcomes(QuizRunRecord run) =>
        [.. run.Segments.Select(s =>
        {
            var questions = run.Questions.Where(q => q.SegmentId == s.SegmentId).ToList();
            return (s.SegmentId, QuizGrading.Outcome(questions.Count(q => q.Grade == QuizGrade.Correct), questions.Count(q => q.Grade == QuizGrade.UnderReview), s.Threshold));
        })];

    internal static QuizResultDto ToResult(QuizRunRecord run, QuizAssignmentRecord assignment, IReadOnlyList<QuizAppealRecord> appeals)
    {
        var followUp = QuizFollowUp.Decide(Outcomes(run));
        var segments = run.Segments.OrderBy(s => s.SegmentName).Select(s =>
        {
            var questions = run.Questions.Where(q => q.SegmentId == s.SegmentId).ToList();
            var correct = questions.Count(q => q.Grade == QuizGrade.Correct);
            var underReview = questions.Count(q => q.Grade == QuizGrade.UnderReview);
            var wrong = questions.Count(q => q.Grade == QuizGrade.Wrong);
            return new QuizResultSegmentDto(s.SegmentId, s.SegmentName, s.Asked, correct, wrong, underReview, s.Threshold, QuizGrading.Outcome(correct, underReview, s.Threshold).ToString().ToLowerInvariant());
        }).ToList();
        return new QuizResultDto(
            run.Id, run.SubmittedAt!.Value,
            new QuizScoreDto(segments.Sum(s => s.Correct), segments.Sum(s => s.Asked)),
            segments,
            [.. run.Questions.OrderBy(q => q.Position).Select(q => new QuizResultQuestionDto(
                q.Id, q.SegmentId, q.Position, q.Text, q.Kind.ToString().ToLowerInvariant(), q.Grade.ToString().ToLowerInvariant(),
                [.. q.Options.OrderBy(o => o.Position).Select(o => new QuizResultOptionDto(o.Id, o.Text, o.IsCorrect, o.IsSelected))],
                appeals.Where(a => a.RunQuestionId == q.Id).Select(a => new QuizResultAppealDto(a.Id, a.State.ToString().ToLowerInvariant(), a.Reason, a.DecisionReason)).FirstOrDefault()))],
            followUp.Kind.ToString().ToLowerInvariant(), followUp.SegmentIds,
            followUp.Kind is QuizFollowUpKind.RepeatSegments or QuizFollowUpKind.RepeatAll && assignment.State == QuizAssignmentState.Open ? assignment.DueOn : null);
    }
}
