using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Shared.Authorization;
using Workforce.Core.Absences;
using Workforce.Infrastructure;

namespace Workforce.Api;

public sealed record BcVacationBody(DateOnly From, DateOnly To);

/// <summary>"Mein Urlaub": account and requests as BC keeps them, for the signed-in person only. For approving see <see cref="VacationApprovalEndpoints"/>.</summary>
public static class OwnVacationEndpoints
{
    private const int MaxDays = 366;

    public static WebApplication MapOwnVacationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/me/bc-vacation", (ClaimsPrincipal user, WorkforceDbContext db, IOwnVacationGateway bc, CancellationToken ct) =>
                ForMe(user, db, number => bc.GetAsync(number, ct), ct))
            .RequireAuthorization(AppPolicies.Privilege(AbsencePrivileges.ReadOwn));

        app.MapPost("/api/me/bc-vacation/requests", async (BcVacationBody body, ClaimsPrincipal user, WorkforceDbContext db, IOwnVacationGateway bc, CancellationToken ct) =>
                body.To < body.From || body.To.DayNumber - body.From.DayNumber > MaxDays
                    ? Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidPeriod")
                    : await ForMe(user, db, number => bc.RequestAsync(number, body.From, body.To, ct), ct))
            .RequireAuthorization(AppPolicies.Privilege(AbsencePrivileges.CreateOwn));
        return app;
    }

    private static async Task<IResult> ForMe(ClaimsPrincipal user, WorkforceDbContext db, Func<string, Task<OwnVacationResult>> call, CancellationToken ct)
    {
        if (user.EmployeeId() is not { } me)
        {
            return Results.Forbid();
        }

        var personnelNumber = await db.People.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => p.PersonnelNumber).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(personnelNumber))
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "UnknownPerson");
        }

        return await call(personnelNumber) switch
        {
            OwnVacationResult.Ok { Vacation: { } vacation } => Results.Ok(vacation),
            OwnVacationResult.Ok => Results.NoContent(),
            OwnVacationResult.Refused refused => Results.Problem(
                statusCode: refused.Reason == "UnknownPerson" ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity,
                title: refused.Reason),
            _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable"),
        };
    }
}
