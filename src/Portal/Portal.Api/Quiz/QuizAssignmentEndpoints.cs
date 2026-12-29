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

/// <summary><c>AssignFrom</c> (<c>yyyy-MM-dd</c>) empty: nobody is assigned automatically. <c>RefreshMonths</c> 0: no refresh.</summary>
public sealed record QuizSettingsDto(string? AssignFrom, int RefreshMonths, int NewHireDays, int RetryDays, int AppealDays, int OverdueDays);

public sealed record SaveQuizSettingsRequest(string? AssignFrom, int? RefreshMonths, int? NewHireDays, int? RetryDays, int? AppealDays, int? OverdueDays);

/// <summary>Single people and/or whole stores (everybody whose main store it is).</summary>
public sealed record AssignQuizRequest(List<Guid>? EmployeeIds, List<Guid>? StoreIds = null);

public sealed record QuizAssignedDto(Guid Id, Guid EmployeeId, DateOnly DueOn);

public sealed record AssignQuizResultDto(IReadOnlyList<QuizAssignedDto> Created, IReadOnlyList<Guid> Skipped);

public sealed record QuizMySegmentDto(Guid Id, string Name);

public sealed record QuizMyRunDto(Guid Id, DateTimeOffset StartedAt, DateTimeOffset? SubmittedAt);

/// <summary><c>Segments</c> empty: the whole quiz, otherwise only these segments (a repetition). <c>Overdue</c>: open and past its due date.</summary>
public sealed record QuizMyAssignmentDto(
    Guid Id, string Reason, DateOnly DueOn, string State, bool Overdue, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt,
    IReadOnlyList<QuizMySegmentDto> Segments, Guid? OpenRunId, IReadOnlyList<QuizMyRunDto> Runs);

public sealed record QuizMineDto(IReadOnlyList<QuizMyAssignmentDto> Items);

/// <summary>
/// Settings, manual assignment and "my quiz" (decision 51, step 3). The administration (<c>quiz:manage-settings</c>) sets the intervals and the deadlines;
/// <c>quiz:assign</c> (scopable) assigns the <b>whole</b> quiz to people or whole stores in reach; everybody with <c>quiz:take-own</c> sees their own obligations.
/// </summary>
public static class QuizAssignmentEndpoints
{
    private const int MaxMonths = 120;
    private const int MaxDays = 365;

    public static WebApplication MapQuizAssignmentEndpoints(this WebApplication app)
    {
        var manage = AppPolicies.Privilege(PortalPrivileges.QuizManageSettings);
        var assign = AppPolicies.Privilege(PortalPrivileges.QuizAssign);
        var take = AppPolicies.Privilege(PortalPrivileges.QuizTake);

        app.MapGet("/api/quiz/settings", async (QuizAssignmentService service, CancellationToken ct) =>
                Answer.Ok(ToDto(await service.GetSettingsAsync(ct))))
            .RequireAuthorization(manage);

        app.MapPut("/api/quiz/settings", async (SaveQuizSettingsRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var validator = new Validator();
                DateOnly? from = null;
                if (!string.IsNullOrWhiteSpace(request.AssignFrom))
                {
                    if (DateOnly.TryParseExact(request.AssignFrom, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
                    {
                        from = parsed;
                    }
                    else
                    {
                        validator.Add("assignFrom", "Bitte ein Datum im Format JJJJ-MM-TT angeben.");
                    }
                }

                Range(validator, "refreshMonths", request.RefreshMonths, 0, MaxMonths);
                Range(validator, "newHireDays", request.NewHireDays, 1, MaxDays);
                Range(validator, "retryDays", request.RetryDays, 1, MaxDays);
                Range(validator, "appealDays", request.AppealDays, 1, MaxDays);
                Range(validator, "overdueDays", request.OverdueDays, 1, MaxDays);
                validator.ThrowIfInvalid();

                var row = await db.QuizSettings.FirstOrDefaultAsync(ct);
                if (row is null)
                {
                    row = new QuizSettingsRecord();
                    db.QuizSettings.Add(row);
                }

                row.AssignFrom = from;
                row.RefreshMonths = request.RefreshMonths!.Value;
                row.NewHireDays = request.NewHireDays!.Value;
                row.RetryDays = request.RetryDays!.Value;
                row.AppealDays = request.AppealDays!.Value;
                row.OverdueDays = request.OverdueDays!.Value;
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row));
            })
            .RequireAuthorization(manage);

        // The stores that can be assigned as a whole: those in the reach of the right.
        app.MapGet("/api/quiz/stores", async (ClaimsPrincipal user, ReportAccess access, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.QuizAssign);
                return Answer.Ok(await StoreAssignment.ListAsync(db, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), s => reach is not null && (reach.Unrestricted || reach.StoreIds.Contains(s)), ct));
            })
            .RequireAuthorization(assign);

        // Manual: always the whole quiz, for people in the reach of the right. A person with an open obligation is skipped.
        app.MapPost("/api/quiz/assignments", async (AssignQuizRequest request, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, QuizNotifier notifier, TimeProvider clock, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.QuizAssign);
                var storeIds = (request.StoreIds ?? []).Distinct().ToList();
                // A store outside the reach is refused as a whole, even if nobody works there.
                if (reach is null || (!reach.Unrestricted && storeIds.Any(s => !reach.StoreIds.Contains(s))))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("assign"));
                }

                var members = await StoreAssignment.MembersAsync(db, storeIds, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), ct);
                var ids = (request.EmployeeIds ?? []).Concat(members).Distinct().ToList();
                if (ids.Count == 0)
                {
                    throw storeIds.Count > 0
                        ? ApiException.Validation("storeIds", "Dieser Filiale ist keine Person als Hauptfiliale zugeordnet.")
                        : ApiException.Validation("employeeIds", "Bitte mindestens eine Person auswählen.");
                }

                var people = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).Select(p => new { p.EmployeeId, p.HomeStoreId }).ToListAsync(ct);
                if (people.Count != ids.Count)
                {
                    throw ApiException.Validation("employeeIds", "Mindestens eine Person ist unbekannt.");
                }

                if (!reach.Unrestricted && people.Any(p => !reach.EmployeeIds.Contains(p.EmployeeId) && (p.HomeStoreId is not { } store || !reach.StoreIds.Contains(store))))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("assign"));
                }

                var settings = await db.QuizSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new QuizSettingsRecord();
                var open = await db.QuizAssignments.AsNoTracking().Where(a => ids.Contains(a.EmployeeId) && a.State == QuizAssignmentState.Open).Select(a => a.EmployeeId).ToListAsync(ct);
                var now = clock.GetUtcNow();
                var due = DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddDays(settings.RetryDays);
                var me = Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : (Guid?)null;
                var created = ids.Where(i => !open.Contains(i))
                    .Select(i => new QuizAssignmentRecord { EmployeeId = i, Reason = QuizAssignmentReason.Manual, AssignedBy = me, CreatedAt = now, DueOn = due }).ToList();
                db.QuizAssignments.AddRange(created);
                foreach (var assignment in created)
                {
                    notifier.AssignedTo(assignment.EmployeeId, assignment.Id, me ?? Guid.Empty);
                }

                await db.SaveChangesAsync(ct);
                return Answer.Created(new AssignQuizResultDto([.. created.Select(a => new QuizAssignedDto(a.Id, a.EmployeeId, a.DueOn))], [.. ids.Where(open.Contains)]));
            })
            .RequireAuthorization(assign);

        app.MapGet("/api/quiz/me", async (ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;
                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                var assignments = await db.QuizAssignments.AsNoTracking().Where(a => a.EmployeeId == me).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
                var ids = assignments.Select(a => a.Id).ToList();
                var runs = await db.QuizRuns.AsNoTracking().Where(r => ids.Contains(r.AssignmentId)).OrderBy(r => r.StartedAt).Select(r => new { r.Id, r.AssignmentId, r.StartedAt, r.SubmittedAt }).ToListAsync(ct);
                var segmentIds = assignments.SelectMany(a => a.ScopeSegmentIds).Distinct().ToList();
                var names = await db.QuizSegments.AsNoTracking().Where(s => segmentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
                return Answer.Ok(new QuizMineDto([.. assignments.Select(a => new QuizMyAssignmentDto(
                    a.Id, a.Reason.ToString().ToLowerInvariant(), a.DueOn, a.State.ToString().ToLowerInvariant(), a.State == QuizAssignmentState.Open && a.DueOn < today,
                    a.CreatedAt, a.CompletedAt,
                    [.. a.ScopeSegmentIds.Select(s => new QuizMySegmentDto(s, names.GetValueOrDefault(s, string.Empty)))],
                    runs.Where(r => r.AssignmentId == a.Id && r.SubmittedAt is null).Select(r => (Guid?)r.Id).FirstOrDefault(),
                    [.. runs.Where(r => r.AssignmentId == a.Id).Select(r => new QuizMyRunDto(r.Id, r.StartedAt, r.SubmittedAt))]))]));
            })
            .RequireAuthorization(take);

        return app;
    }

    private static void Range(Validator validator, string field, int? value, int min, int max)
    {
        if (value is not { } v || v < min || v > max)
        {
            validator.Add(field, $"Bitte eine Zahl von {min} bis {max} angeben.");
        }
    }

    private static QuizSettingsDto ToDto(QuizSettingsRecord s) =>
        new(s.AssignFrom?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), s.RefreshMonths, s.NewHireDays, s.RetryDays, s.AppealDays, s.OverdueDays);
}
