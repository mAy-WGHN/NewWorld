using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Shared.Authorization;
using Workforce.Core.Absences;
using Workforce.Infrastructure;

namespace Workforce.Api;

/// <summary>A request with what the signed-in person may do; <c>EmployeeId</c> and <c>StoreId</c> only if the person is known here.</summary>
public sealed record VacationApprovalDto(BcApprovalRequest Request, Guid? EmployeeId, Guid? StoreId, bool CanDecideAsSupervisor, bool CanDecideAsHumanResources, bool Waiting);

/// <summary><c>Everybody</c>: the list has the requests of all persons (HR), otherwise only those of the own team.</summary>
public sealed record VacationApprovalsDto(bool Everybody, IReadOnlyList<VacationApprovalDto> Requests);

public sealed record VacationApprovalCountDto(int Waiting);

public sealed record VacationDecisionBody(string? RequestedAt, string? Step, bool Approve, string? Reason);

/// <summary>
/// "Genehmigungen": vacation requests of BC in two steps. Who is whose supervisor says BC (employee card); who belongs to HR says the
/// privilege <c>absence:approve-final</c>. BC books the decision and sends the mails.
/// </summary>
public static class VacationApprovalEndpoints
{
    /// <summary>How long decided requests stay in the list after the vacation.</summary>
    private const int DecidedDays = 90;

    private const int MaxReasonLength = 250;
    private const int MaxRequestedAtLength = 50;

    public static WebApplication MapVacationApprovalEndpoints(this WebApplication app)
    {
        app.MapGet("/api/vacation-approvals", (ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, IVacationApprovalGateway bc, AbsenceService absences, CancellationToken ct) =>
                WithList(user, auth, db, bc, absences, async (everybody, rows) =>
                {
                    var numbers = rows.Select(r => r.Request.PersonnelNumber).Distinct().ToList();
                    var people = (await db.People.AsNoTracking().Where(p => p.PersonnelNumber != null && numbers.Contains(p.PersonnelNumber)).Select(p => new { PersonnelNumber = p.PersonnelNumber!, p.EmployeeId, p.HomeStoreId }).ToListAsync(ct))
                        .GroupBy(p => p.PersonnelNumber).ToDictionary(g => g.Key, g => g.First());
                    return Results.Ok(new VacationApprovalsDto(everybody,
                    [
                        .. rows.OrderBy(r => r.Request.From).Select(r =>
                        {
                            var person = people.GetValueOrDefault(r.Request.PersonnelNumber);
                            return new VacationApprovalDto(r.Request, person?.EmployeeId, person?.HomeStoreId, r.Rights.AsSupervisor, r.Rights.AsHumanResources, r.Rights.Waiting);
                        }),
                    ]));
                }, ct))
            .RequireAuthorization();

        app.MapGet("/api/vacation-approvals/count", (ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, IVacationApprovalGateway bc, AbsenceService absences, CancellationToken ct) =>
                WithList(user, auth, db, bc, absences, (_, rows) => Task.FromResult(Results.Ok(new VacationApprovalCountDto(rows.Count(r => r.Rights.Waiting)))), ct))
            .RequireAuthorization();

        app.MapPost("/api/vacation-approvals/{requestId:guid}/decision", async (
                Guid requestId, VacationDecisionBody body, ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, IVacationApprovalGateway bc, CancellationToken ct) =>
            {
                if (!Enum.TryParse<VacationApprovalStep>(body.Step, out var step) || step is VacationApprovalStep.Unknown || !Enum.IsDefined(step)
                    || body.RequestedAt is not { Length: > 0 and <= MaxRequestedAtLength })
                {
                    return Problem(StatusCodes.Status422UnprocessableEntity, "InvalidRequest");
                }

                if (!await Holds(auth, user, step == VacationApprovalStep.HumanResources ? AbsencePrivileges.ApproveFinal : AbsencePrivileges.Approve))
                {
                    return Results.Forbid();
                }

                var reason = body.Approve ? null : body.Reason?.Trim();
                if (!body.Approve && string.IsNullOrEmpty(reason))
                {
                    return Problem(StatusCodes.Status422UnprocessableEntity, "ReasonRequired");
                }

                if (reason?.Length > MaxReasonLength)
                {
                    return Problem(StatusCodes.Status422UnprocessableEntity, "InvalidRequest");
                }

                return await PersonnelNumberAsync(user, db, ct) is not { } me
                    ? Problem(StatusCodes.Status404NotFound, "UnknownPerson")
                    : await bc.DecideAsync(me, requestId, body.RequestedAt, step, body.Approve, reason, ct) is var result && result is VacationApprovalResult.Ok
                        ? Results.NoContent()
                        : Failure(result);
            })
            .RequireAuthorization();

        return app;
    }

    private static async Task<IResult> WithList(
        ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, IVacationApprovalGateway bc, AbsenceService absences,
        Func<bool, IReadOnlyList<(BcApprovalRequest Request, VacationApprovalRights Rights)>, Task<IResult>> answer, CancellationToken ct)
    {
        var isHumanResources = await Holds(auth, user, AbsencePrivileges.ApproveFinal);
        var isSupervisor = await Holds(auth, user, AbsencePrivileges.Approve);
        if (!isHumanResources && !isSupervisor)
        {
            return Results.Forbid();
        }

        if (await PersonnelNumberAsync(user, db, ct) is not { } me)
        {
            return Problem(StatusCodes.Status404NotFound, "UnknownPerson");
        }

        return await bc.GetAsync(isHumanResources ? null : me, absences.TodayLocal.AddDays(-DecidedDays), ct) switch
        {
            VacationApprovalResult.Ok ok => await answer(isHumanResources, [.. ok.Requests.Select(r => (r, VacationApprovalRights.For(r, me, isSupervisor, isHumanResources)))]),
            var failure => Failure(failure),
        };
    }

    private static IResult Failure(VacationApprovalResult result) => result switch
    {
        VacationApprovalResult.Refused { Reason: "UnknownPerson" or "NotFound" } r => Problem(StatusCodes.Status404NotFound, r.Reason),
        VacationApprovalResult.Refused { Reason: "NotResponsible" or "OwnRequest" } r => Problem(StatusCodes.Status403Forbidden, r.Reason),
        VacationApprovalResult.Refused { Reason: "AlreadyDecided" } r => Problem(StatusCodes.Status409Conflict, r.Reason),
        VacationApprovalResult.Refused r => Problem(StatusCodes.Status422UnprocessableEntity, r.Reason),
        _ => Problem(StatusCodes.Status503ServiceUnavailable, "BcUnavailable"),
    };

    private static IResult Problem(int status, string title) => Results.Problem(statusCode: status, title: title);

    private static async Task<bool> Holds(IAuthorizationService auth, ClaimsPrincipal user, string privilege) =>
        (await auth.AuthorizeAsync(user, AppPolicies.Privilege(privilege))).Succeeded;

    private static async Task<string?> PersonnelNumberAsync(ClaimsPrincipal user, WorkforceDbContext db, CancellationToken ct) =>
        user.EmployeeId() is { } me
        && await db.People.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => p.PersonnelNumber).FirstOrDefaultAsync(ct) is { Length: > 0 } number
            ? number
            : null;
}
