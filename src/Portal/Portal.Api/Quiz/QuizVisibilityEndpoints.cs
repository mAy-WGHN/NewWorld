using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.CashRegisters;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Logbook;
using Portal.Infrastructure.Quiz;
using Shared.Authorization;

namespace Portal.Api.Quiz;

public sealed record QuizScoreSegmentDto(string Name, int Asked, int Correct, int Wrong, int UnderReview, string Outcome);

/// <summary>The points of the latest submitted run: total and per segment, never the questions.</summary>
public sealed record QuizPersonScoreDto(DateTimeOffset SubmittedAt, int Correct, int Asked, IReadOnlyList<QuizScoreSegmentDto> Segments);

/// <summary>
/// A person in the overview. <c>Status</c>: <c>none</c> (never assigned), <c>open</c>, <c>overdue</c>, <c>done</c>. <c>Score</c> only for those who may see scores;
/// <c>SharedFailedSegments</c> are the segments a team showed the store managers (no details).
/// </summary>
public sealed record QuizPersonDto(
    Guid EmployeeId, string Name, Guid? HomeStoreId, string Status, DateOnly? DueOn, DateTimeOffset? LastCompletedAt, QuizPersonScoreDto? Score, IReadOnlyList<string> SharedFailedSegments);

public sealed record ShareQuizFailuresRequest(List<Guid>? SegmentIds);

public sealed record SharedQuizFailuresDto(IReadOnlyList<string> Shared);

public sealed record QuizQuestionStatisticDto(Guid QuestionId, string Text, bool IsActive, int Asked, int Correct, int Wrong, int UnderReview, double WrongRate, int OpenAppeals, int AcceptedAppeals, int RejectedAppeals);

public sealed record QuizSegmentStatisticsDto(int Runs, IReadOnlyList<QuizQuestionStatisticDto> Questions);

/// <summary>
/// Who sees what (decision 51, step 5). Supervisors (<c>quiz:read-status</c>) see the <b>status</b> of the people in reach, special roles
/// (<c>quiz:read-scores</c>) also the points, district leaders always the status of their district. Teams see the statistics of their own segment and can
/// show failed segments of theirs to the store managers (<c>quiz:share-failures</c>). Class 2: nothing of this leaves the Portal.
/// </summary>
public static class QuizVisibilityEndpoints
{
    public static WebApplication MapQuizVisibilityEndpoints(this WebApplication app)
    {
        var share = AppPolicies.Privilege(PortalPrivileges.QuizShareFailures);

        app.MapGet("/api/quiz/people", async (string? query, ClaimsPrincipal user, ReportAccess access, LogbookStructureStore structures, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var scores = access.ReachOf(user, PortalPrivileges.QuizReadScores);
                var status = access.ReachOf(user, PortalPrivileges.QuizReadStatus);
                var district = CashRegisterReach.DistrictStores(await structures.LoadAsync(ct), me);
                if (scores is null && status is null && district.Count == 0)
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                var text = (query ?? string.Empty).Trim();
                var people = await db.People.AsNoTracking().Where(p => p.ExitDate == null || p.ExitDate > today).OrderBy(p => p.Name).ToListAsync(ct);
                var visible = people.Where(p => In(status, p.EmployeeId, p.HomeStoreId) || In(scores, p.EmployeeId, p.HomeStoreId) || (p.HomeStoreId is { } s && district.Contains(s))).ToList();
                if (text.Length > 0)
                {
                    visible = [.. visible.Where(p => p.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))];
                }

                var ids = visible.Select(p => p.EmployeeId).ToList();
                var assignments = (await db.QuizAssignments.AsNoTracking().Where(a => ids.Contains(a.EmployeeId)).ToListAsync(ct)).ToLookup(a => a.EmployeeId);
                var shares = (await db.QuizFailureShares.AsNoTracking().Where(s => ids.Contains(s.EmployeeId)).ToListAsync(ct)).ToLookup(s => s.EmployeeId);
                var segmentNames = await db.QuizSegments.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
                var scoreIds = visible.Where(p => In(scores, p.EmployeeId, p.HomeStoreId)).Select(p => p.EmployeeId).ToList();
                var latest = await LatestRunsAsync(db, scoreIds, ct);

                return Answer.Ok(visible.Select(p =>
                {
                    var own = assignments[p.EmployeeId].ToList();
                    var open = own.Where(a => a.State == QuizAssignmentState.Open).OrderBy(a => a.DueOn).FirstOrDefault();
                    var lastPassed = own.Where(a => a.State == QuizAssignmentState.Passed).Select(a => a.CompletedAt).Max();
                    var state = open is not null ? (open.DueOn < today ? "overdue" : "open") : lastPassed is not null ? "done" : "none";
                    var shared = shares[p.EmployeeId].Where(s => lastPassed is null || s.SharedAt > lastPassed).Select(s => segmentNames.GetValueOrDefault(s.SegmentId, string.Empty)).Order().ToList();
                    return new QuizPersonDto(p.EmployeeId, p.Name, p.HomeStoreId, state, open?.DueOn, lastPassed, latest.TryGetValue(p.EmployeeId, out var run) ? ToScore(run) : null, shared);
                }));
            })
            .RequireAuthorization();

        // A team shows the store managers in which of ITS segments a person failed (no details). Valid until the person's next passed quiz.
        app.MapPost("/api/quiz/people/{employeeId:guid}/share-failures", async (Guid employeeId, ShareQuizFailuresRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, QuizNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == employeeId, ct) ?? throw ApiException.NotFound();
                if (!In(access.ReachOf(user, PortalPrivileges.QuizShareFailures), person.EmployeeId, person.HomeStoreId))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("share"));
                }

                var run = (await LatestRunsAsync(db, [employeeId], ct)).GetValueOrDefault(employeeId);
                var segments = await db.QuizSegments.AsNoTracking().ToListAsync(ct);
                var failed = run is null
                    ? []
                    : segments.Where(s => run.Segments.Any(r => r.SegmentId == s.Id) && Outcome(run, s.Id) == QuizOutcome.Failed
                        && access.ReachOf(user, QuizSegmentRules.ManagePrivilege(s.Key)) is not null
                        && (request.SegmentIds is not { Count: > 0 } wanted || wanted.Contains(s.Id))).ToList();
                if (failed.Count == 0)
                {
                    throw ApiException.Conflict("Es gibt kein nicht bestandenes Segment Ihres Bereichs, das gezeigt werden könnte.");
                }

                var now = clock.GetUtcNow();
                var me = Me(user);
                var existing = await db.QuizFailureShares.Where(s => s.EmployeeId == employeeId).ToListAsync(ct);
                foreach (var segment in failed)
                {
                    var row = existing.FirstOrDefault(s => s.SegmentId == segment.Id);
                    if (row is null)
                    {
                        db.QuizFailureShares.Add(new QuizFailureShareRecord { EmployeeId = employeeId, SegmentId = segment.Id, SharedBy = me, SharedAt = now });
                    }
                    else
                    {
                        row.SharedBy = me;
                        row.SharedAt = now;
                    }
                }

                notifier.FailuresWereShared(employeeId, person.HomeStoreId, now, me);
                await db.SaveChangesAsync(ct);
                return Answer.Ok(new SharedQuizFailuresDto([.. failed.Select(s => s.Name).Order()]));
            })
            .RequireAuthorization(share);

        app.MapGet("/api/quiz/segments/{key}/statistics", async (string key, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var segment = await QuizSegmentEndpoints.OwnSegmentAsync(key, user, access, db, ct);
                var submitted = db.QuizRuns.Where(r => r.SubmittedAt != null);
                var rows = await db.QuizRunQuestions.AsNoTracking().Where(q => q.SegmentId == segment.Id && submitted.Any(r => r.Id == q.RunId)).Select(q => new { q.Id, q.QuestionId, q.Grade }).ToListAsync(ct);
                var appeals = await db.QuizAppeals.AsNoTracking().Where(a => a.SegmentId == segment.Id).Select(a => new { a.RunQuestionId, a.State }).ToListAsync(ct);
                var questionOf = rows.ToDictionary(r => r.Id, r => r.QuestionId);
                var questions = await db.QuizQuestions.AsNoTracking().Where(q => q.SegmentId == segment.Id).ToListAsync(ct);
                var runs = await db.QuizRunSegments.AsNoTracking().CountAsync(s => s.SegmentId == segment.Id && submitted.Any(r => r.Id == s.RunId), ct);
                var list = questions.Select(q =>
                {
                    var own = rows.Where(r => r.QuestionId == q.Id).ToList();
                    var mine = appeals.Where(a => questionOf.TryGetValue(a.RunQuestionId, out var id) && id == q.Id).ToList();
                    var wrong = own.Count(r => r.Grade == QuizGrade.Wrong);
                    return new QuizQuestionStatisticDto(
                        q.Id, q.Text, q.IsActive, own.Count, own.Count(r => r.Grade == QuizGrade.Correct), wrong, own.Count(r => r.Grade == QuizGrade.UnderReview),
                        own.Count == 0 ? 0 : (double)wrong / own.Count,
                        mine.Count(a => a.State == QuizAppealState.Open), mine.Count(a => a.State == QuizAppealState.Accepted), mine.Count(a => a.State == QuizAppealState.Rejected));
                }).OrderByDescending(s => s.WrongRate).ThenByDescending(s => s.Asked).ToList();
                return Answer.Ok(new QuizSegmentStatisticsDto(runs, list));
            })
            .RequireAuthorization();

        return app;
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static bool In(PrivilegeReach? reach, Guid employeeId, Guid? homeStoreId) =>
        reach is not null && (reach.Unrestricted || reach.EmployeeIds.Contains(employeeId) || (homeStoreId is { } store && reach.StoreIds.Contains(store)));

    private static QuizOutcome Outcome(QuizRunRecord run, Guid segmentId)
    {
        var segment = run.Segments.First(s => s.SegmentId == segmentId);
        var questions = run.Questions.Where(q => q.SegmentId == segmentId).ToList();
        return QuizGrading.Outcome(questions.Count(q => q.Grade == QuizGrade.Correct), questions.Count(q => q.Grade == QuizGrade.UnderReview), segment.Threshold);
    }

    /// <summary>The latest submitted run of each person with its segments and questions (grades only are needed, the answers are not read).</summary>
    private static async Task<Dictionary<Guid, QuizRunRecord>> LatestRunsAsync(PortalDbContext db, List<Guid> employeeIds, CancellationToken ct)
    {
        if (employeeIds.Count == 0)
        {
            return [];
        }

        var runs = await db.QuizRuns.AsNoTracking().Include(r => r.Segments).Include(r => r.Questions).AsSplitQuery()
            .Where(r => employeeIds.Contains(r.EmployeeId) && r.SubmittedAt != null).ToListAsync(ct);
        return runs.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.SubmittedAt).ThenByDescending(r => r.Id).First());
    }

    private static QuizPersonScoreDto ToScore(QuizRunRecord run)
    {
        var segments = run.Segments.OrderBy(s => s.SegmentName).Select(s =>
        {
            var questions = run.Questions.Where(q => q.SegmentId == s.SegmentId).ToList();
            return new QuizScoreSegmentDto(
                s.SegmentName, s.Asked, questions.Count(q => q.Grade == QuizGrade.Correct), questions.Count(q => q.Grade == QuizGrade.Wrong), questions.Count(q => q.Grade == QuizGrade.UnderReview),
                Outcome(run, s.SegmentId).ToString().ToLowerInvariant());
        }).ToList();
        return new QuizPersonScoreDto(run.SubmittedAt!.Value, segments.Sum(s => s.Correct), segments.Sum(s => s.Asked), segments);
    }
}
