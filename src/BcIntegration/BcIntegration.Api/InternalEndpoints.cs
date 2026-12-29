using BcIntegration.Core.Errors;
using BcIntegration.Core.Login;
using System.Globalization;
using System.Text.RegularExpressions;
using BcIntegration.Core.MasterData;
using BcIntegration.Core.TimeRegistration;
using BcIntegration.Core.Vacation;
using Shared.Authorization;

namespace BcIntegration.Api;

/// <summary>Internal endpoints. Each one requires its own service role; there are no endpoints for frontends.</summary>
public static partial class InternalEndpoints
{
    private const int MaxPinLength = 64;
    private const int MaxCommentLength = 250;

    [GeneratedRegex("^[A-Za-z0-9._-]{1,20}$")]
    private static partial Regex PersonnelNumberPattern();

    public static WebApplication MapInternalEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/internal");

        // Publishes EmployeeDataErasureRequested to all services with copies and stops further copies of the person.
        group.MapPost("/employees/{employeeId:guid}/erasure", async (Guid employeeId, EmployeeErasure erasure, CancellationToken cancellationToken) =>
                await erasure.RequestAsync(employeeId, cancellationToken) ? Results.Accepted() : Results.NotFound())
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.EmployeeErasureRequest));

        // BC compares the PIN; the answer is only yes/no and the name. No body, PIN or error text is ever logged or returned.
        group.MapPost("/employees/verify-pin", async (VerifyPinRequest request, IBcPinVerifier verifier, CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.PersonnelNumber) || string.IsNullOrWhiteSpace(request.Pin) || request.Pin.Length > MaxPinLength)
                {
                    return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidRequest");
                }

                try
                {
                    var check = await verifier.VerifyAsync(request.PersonnelNumber, request.Pin, cancellationToken);
                    return Results.Ok(new VerifyPinResponse(check.Authenticated, check.EmployeeName));
                }
                catch (Exception ex) when (ex is BcTransientFailureException or BcTechnicalFailureException)
                {
                    // "BC unavailable" must be distinguishable from "BC says no": the caller falls back to its last known state.
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable");
                }
            })
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.PinVerify));

        // Raw stamps of one person for one month (month=yyyy-MM), read live from BC. Workforce decides who may see whose stamps;
        // this endpoint only reads for a service. 404: BC does not know the personnel number.
        group.MapGet("/employees/{personnelNumber}/time-entries", async (string personnelNumber, string? month, IBcTimeEntrySource source, CancellationToken cancellationToken) =>
            {
                if (!PersonnelNumberPattern().IsMatch(personnelNumber)
                    || !DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
                {
                    return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidRequest");
                }

                try
                {
                    var last = first.AddMonths(1).AddDays(-1);
                    var entries = await source.GetTimeEntriesAsync(personnelNumber, first, last, cancellationToken);
                    return entries is null
                        ? Results.NotFound()
                        : Results.Ok(new TimeEntriesResponse(personnelNumber, first.ToString("yyyy-MM", CultureInfo.InvariantCulture), entries));
                }
                catch (Exception ex) when (ex is BcTransientFailureException or BcTechnicalFailureException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable");
                }
            })
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.TimeEntriesRead));

        MapTimeClock(group);


        MapPayMonth(group);
        MapOwnVacation(group);

        // Vacation accounts (all vacation years) of one person, read live from BC. BC leads these data. 404: unknown personnel number.
        group.MapGet("/employees/{personnelNumber}/vacation-accounts", async (string personnelNumber, IBcVacationSource source, CancellationToken cancellationToken) =>
            {
                if (!PersonnelNumberPattern().IsMatch(personnelNumber))
                {
                    return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidRequest");
                }

                try
                {
                    var accounts = await source.GetAccountsAsync(personnelNumber, cancellationToken);
                    return accounts is null ? Results.NotFound() : Results.Ok(new VacationAccountsResponse(personnelNumber, accounts));
                }
                catch (Exception ex) when (ex is BcTransientFailureException or BcTechnicalFailureException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable");
                }
            })
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.VacationRead));

        // Absence requests of one person that touch a year (year=yyyy), with BC's approval status.
        group.MapGet("/employees/{personnelNumber}/vacation-requests", async (string personnelNumber, string? year, IBcVacationSource source, CancellationToken cancellationToken) =>
            {
                if (!PersonnelNumberPattern().IsMatch(personnelNumber)
                    || !int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var yearNumber) || yearNumber is not (>= 2000 and <= 2100))
                {
                    return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidRequest");
                }

                try
                {
                    var requests = await source.GetRequestsAsync(personnelNumber, new DateOnly(yearNumber, 1, 1), new DateOnly(yearNumber, 12, 31), cancellationToken);
                    return requests is null ? Results.NotFound() : Results.Ok(new VacationRequestsResponse(personnelNumber, yearNumber, requests));
                }
                catch (Exception ex) when (ex is BcTransientFailureException or BcTechnicalFailureException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable");
                }
            })
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.VacationRead));

        return app;
    }

    /// <summary>Stamping. Workforce decides who the person is; 409 is a refusal of BC (title = reason), 503 means the outcome is unclear.</summary>
    private static void MapTimeClock(RouteGroupBuilder group)
    {
        group.MapGet("/employees/{personnelNumber}/time-clock", async (string personnelNumber, IBcTimeClock clock, CancellationToken cancellationToken) =>
                await CallClock(personnelNumber, async () =>
                {
                    var (day, rejection) = await clock.GetDayAsync(personnelNumber, cancellationToken);
                    return day is null ? Refused(rejection!.Value) : Results.Ok(day);
                }))
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.TimeClockUse));

        group.MapPost("/employees/{personnelNumber}/stamps", async (string personnelNumber, StampRequest request, IBcTimeClock clock, CancellationToken cancellationToken) =>
                !Enum.TryParse<BcStampDirection>(request.Direction, out var direction) || direction is BcStampDirection.Unknown || !Enum.IsDefined(direction)
                    ? Invalid()
                    : await CallClock(personnelNumber, async () =>
                        await clock.StampAsync(personnelNumber, direction, cancellationToken) is { } rejection ? Refused(rejection) : Results.NoContent()))
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.TimeClockUse));

        group.MapPost("/employees/{personnelNumber}/time-comment", async (string personnelNumber, TimeCommentRequest request, IBcTimeClock clock, CancellationToken cancellationToken) =>
                string.IsNullOrWhiteSpace(request.Comment) || request.Comment.Length > MaxCommentLength
                    ? Invalid()
                    : await CallClock(personnelNumber, async () =>
                        await clock.CommentAsync(personnelNumber, request.Comment.Trim(), cancellationToken) is { } rejection ? Refused(rejection) : Results.NoContent()))
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.TimeClockUse));
    }

    private static IResult Invalid() => Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "InvalidRequest");

    // Paid hours per day of one month as BC calculates them. 404 with a title: unknown person or no salary period.
    private static void MapPayMonth(RouteGroupBuilder group) =>
        group.MapGet("/employees/{personnelNumber}/month-pay", async (string personnelNumber, string? month, IBcPayMonthSource source, CancellationToken cancellationToken) =>
            {
                if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
                {
                    return Invalid();
                }

                return await CallClock(personnelNumber, async () =>
                {
                    var (result, refusal) = await source.GetPayMonthAsync(personnelNumber, first, cancellationToken);
                    return result is null
                        ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: refusal.ToString())
                        : Results.Ok(result);
                });
            })
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.TimeEntriesRead));

    // Own vacation through the functions of the HR tool. 404/409 with a title: refused by BC; 503: outcome unclear.
    private static void MapOwnVacation(RouteGroupBuilder group)
    {
        group.MapGet("/employees/{personnelNumber}/vacation", async (string personnelNumber, IBcVacationDesk desk, CancellationToken cancellationToken) =>
                await CallClock(personnelNumber, async () =>
                {
                    var (vacation, refusal) = await desk.GetOwnAsync(personnelNumber, cancellationToken);
                    return vacation is null ? Refused(refusal!.Value) : Results.Ok(vacation);
                }))
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.VacationUse));

        group.MapPost("/employees/{personnelNumber}/vacation", async (string personnelNumber, VacationPeriod period, IBcVacationDesk desk, CancellationToken cancellationToken) =>
                period.To < period.From || period.To.DayNumber - period.From.DayNumber > MaxVacationDays
                    ? Invalid()
                    : await CallClock(personnelNumber, async () =>
                        await desk.RequestAsync(personnelNumber, period.From, period.To, cancellationToken) is { } refusal ? Refused(refusal) : Results.NoContent()))
            .RequireAuthorization(AppPolicies.ServiceRole(BcIntegrationRoles.VacationUse));
    }

    /// <summary>BC walks through the period day by day.</summary>
    private const int MaxVacationDays = 366;

    private static IResult Refused(BcVacationRefusal refusal) => Results.Problem(
        statusCode: refusal == BcVacationRefusal.UnknownPerson ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict,
        title: refusal.ToString());

    private static IResult Refused(BcClockRejection rejection) => Results.Problem(
        statusCode: rejection == BcClockRejection.UnknownPerson ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict,
        title: rejection.ToString());

    private static async Task<IResult> CallClock(string personnelNumber, Func<Task<IResult>> call)
    {
        if (!PersonnelNumberPattern().IsMatch(personnelNumber))
        {
            return Invalid();
        }

        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is BcTransientFailureException or BcTechnicalFailureException)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "BcUnavailable");
        }
    }
}

public sealed record StampRequest(string Direction);

public sealed record VacationPeriod(DateOnly From, DateOnly To);

public sealed record TimeCommentRequest(string Comment);

public sealed record VerifyPinRequest(string PersonnelNumber, string Pin);

public sealed record VerifyPinResponse(bool Authenticated, string? EmployeeName);

public sealed record TimeEntriesResponse(string PersonnelNumber, string Month, IReadOnlyList<BcTimeEntry> Entries);

public sealed record VacationAccountsResponse(string PersonnelNumber, IReadOnlyList<BcVacationAccount> Accounts);

public sealed record VacationRequestsResponse(string PersonnelNumber, int Year, IReadOnlyList<BcVacationRequest> Requests);
