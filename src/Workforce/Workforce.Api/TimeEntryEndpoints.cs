using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shared.Authorization;
using Workforce.Core.Absences;
using Workforce.Core.TimeEntries;
using Workforce.Infrastructure;
using Workforce.Infrastructure.TimeEntries;

namespace Workforce.Api;

/// <summary>
/// Monthly overview of the time stamps, read live from BC through BC Integration. Class 2 data: the person themself
/// (<see cref="TimeEntryPrivileges.ReadOwn"/>) and holders of <see cref="TimeEntryPrivileges.Read"/> for that person (HR). Another person's
/// stamps are refused (403), not hidden. The stamps are raw: HR's break and correction rules are not applied.
/// </summary>
public static class TimeEntryEndpoints
{
    public static WebApplication MapTimeEntryEndpoints(this WebApplication app)
    {
        app.MapGet("/api/me/time-entries", async (string? month, ClaimsPrincipal user, WorkforceDbContext db, ITimeEntryGateway gateway, CancellationToken ct) =>
                user.EmployeeId() is not { } me ? Results.Forbid() : await Month(db, gateway, me, month, ct))
            .RequireAuthorization(AppPolicies.Privilege(TimeEntryPrivileges.ReadOwn));

        app.MapGet("/api/employees/{employeeId:guid}/time-entries", async (
                Guid employeeId, string? month, ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, ITimeEntryGateway gateway, CancellationToken ct) =>
                !await Endpoints.Allows(auth, user, new EmployeeResource(employeeId), TimeEntryPrivileges.Read) ? Results.Forbid() : await Month(db, gateway, employeeId, month, ct))
            .RequireAuthorization();

        // The own paid hours per day, calculated by BC (work, travel, break): the numbers of the monthly check, not of the raw stamps.
        app.MapGet("/api/me/time-month", async (string? month, ClaimsPrincipal user, WorkforceDbContext db, ITimeClockGateway clock, CancellationToken ct) =>
            {
                if (user.EmployeeId() is not { } me)
                {
                    return Results.Forbid();
                }

                if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
                {
                    return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidMonth");
                }

                var personnelNumber = await db.People.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => p.PersonnelNumber).FirstOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(personnelNumber))
                {
                    return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "UnknownPerson");
                }

                return await clock.GetPayMonthAsync(personnelNumber, first.ToString("yyyy-MM", CultureInfo.InvariantCulture), ct) switch
                {
                    PayMonthResult.Found found => Results.Ok(found.Month),
                    PayMonthResult.Refused refused => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: refused.Reason),
                    _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable"),
                };
            })
            .RequireAuthorization(AppPolicies.Privilege(TimeEntryPrivileges.ReadOwn));

        MapTimeClock(app);
        return app;
    }

    private const int MaxCommentLength = 250;

    /// <summary>The time clock: always for the signed-in person only; the personnel number comes from the employee copy, never from the request.</summary>
    private static void MapTimeClock(WebApplication app)
    {
        app.MapGet("/api/me/time-clock", async (ClaimsPrincipal user, WorkforceDbContext db, ITimeClockGateway clock, TimeProvider time, IOptions<WorkforceOptions> options, CancellationToken ct) =>
                await Clock(user, db, async (me, number) =>
                {
                    var result = await clock.GetDayAsync(number, ct);
                    if (result is not ClockResult.Ok { Day: { } day })
                    {
                        return result;
                    }

                    var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZoneId);
                    var startedAt = await db.TimeClockPauses.AsNoTracking().Where(p => p.EmployeeId == me).Select(p => (DateTimeOffset?)p.StartedAt).FirstOrDefaultAsync(ct);
                    DateTime? started = startedAt is { } at ? TimeZoneInfo.ConvertTime(at, zone).DateTime : null;
                    var onBreak = ClockPause.IsOnBreak(day, started, TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
                    return new ClockResult.Ok(day with { OnBreak = onBreak });
                }, ct))
            .RequireAuthorization(AppPolicies.Privilege(TimeEntryPrivileges.StampOwn));

        app.MapPost("/api/me/time-clock/stamps", async (StampBody body, ClaimsPrincipal user, WorkforceDbContext db, ITimeClockGateway clock, TimeProvider time, CancellationToken ct) =>
                !Enum.TryParse<StampDirection>(body.Direction, out var direction) || direction is StampDirection.Unknown || !Enum.IsDefined(direction)
                    ? Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidDirection")
                    : await Clock(user, db, async (me, number) =>
                    {
                        var result = await clock.StampAsync(number, direction, ct);
                        if (result is ClockResult.Ok)
                        {
                            await RememberBreak(db, me, direction == StampDirection.PauseStart ? time.GetUtcNow() : null, ct);
                        }

                        return result;
                    }, ct))
            .RequireAuthorization(AppPolicies.Privilege(TimeEntryPrivileges.StampOwn));

        app.MapPost("/api/me/time-clock/comment", async (CommentBody body, ClaimsPrincipal user, WorkforceDbContext db, ITimeClockGateway clock, CancellationToken ct) =>
                body.Comment?.Trim() is not { Length: > 0 and <= MaxCommentLength } comment
                    ? Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidComment")
                    : await Clock(user, db, (_, number) => clock.CommentAsync(number, comment, ct), ct))
            .RequireAuthorization(AppPolicies.Privilege(TimeEntryPrivileges.StampOwn));
    }

    /// <summary>A start time keeps the break; <c>null</c> (any other stamp) forgets it.</summary>
    private static async Task RememberBreak(WorkforceDbContext db, Guid employeeId, DateTimeOffset? startedAt, CancellationToken ct)
    {
        var record = await db.TimeClockPauses.FirstOrDefaultAsync(p => p.EmployeeId == employeeId, ct);
        if (startedAt is not { } at)
        {
            if (record is not null)
            {
                db.TimeClockPauses.Remove(record);
            }
        }
        else if (record is null)
        {
            db.TimeClockPauses.Add(new TimeClockPauseRecord { EmployeeId = employeeId, StartedAt = at });
        }
        else
        {
            record.StartedAt = at;
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<IResult> Clock(ClaimsPrincipal user, WorkforceDbContext db, Func<Guid, string, Task<ClockResult>> call, CancellationToken ct)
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

        return await call(me, personnelNumber) switch
        {
            ClockResult.Ok { Day: { } day } => Results.Ok(day),
            ClockResult.Ok => Results.NoContent(),
            ClockResult.Refused refused => Results.Problem(
                statusCode: refused.Reason == "UnknownPerson" ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict, title: refused.Reason),
            _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable"),
        };
    }

    private static async Task<IResult> Month(WorkforceDbContext db, ITimeEntryGateway gateway, Guid employeeId, string? month, CancellationToken ct)
    {
        if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
        {
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidMonth");
        }

        // The copy from BC knows everybody; only people created here and not yet taken over by BC are found by their card alone.
        var personnelNumber = await db.People.AsNoTracking().Where(p => p.EmployeeId == employeeId).Select(p => p.PersonnelNumber).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(personnelNumber))
        {
            personnelNumber = await db.EmployeeCards.AsNoTracking().Where(c => c.EmployeeId == employeeId).Select(c => c.PersonnelNumber).FirstOrDefaultAsync(ct);
        }

        if (string.IsNullOrWhiteSpace(personnelNumber))
        {
            return Results.NotFound();
        }

        var normalised = first.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        return await gateway.GetMonthAsync(personnelNumber, normalised, ct) switch
        {
            TimeEntryResult.Found found => Results.Ok(new TimeEntriesDto(employeeId, normalised, found.Entries)),
            TimeEntryResult.UnknownPerson => Results.NotFound(),
            _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable"),
        };
    }
}

public sealed record StampBody(string? Direction);

public sealed record CommentBody(string? Comment);

public sealed record TimeEntriesDto(Guid EmployeeId, string Month, IReadOnlyList<TimeEntryLine> Entries);
