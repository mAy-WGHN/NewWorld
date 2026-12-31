using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Shared.Authorization;
using Workforce.Core.Employees;
using Workforce.Core.Rosters;
using Workforce.Infrastructure;

namespace Workforce.Api;

/// <summary>Released roster of a store; <c>EmployeeId</c> only for people known here.</summary>
public sealed record RosterEntryDto(
    Guid? EmployeeId, string Name, DateOnly Date, bool Unavailable, TimeOnly? Start, TimeOnly? End, bool EndsNextDay, decimal Hours, string? WorkRole, string? WorkLocation, string? WorkLocationName);

/// <summary>
/// What BC leads and the portal only shows: employee and cashier card, and the roster per store. Who sees what is decided here; BC Integration
/// delivers it for this service only.
/// </summary>
public static class BcMasterDataEndpoints
{
    private const int MaxRosterDays = 42;

    internal static bool IsRosterPeriod(DateOnly from, DateOnly to) => to >= from && to.DayNumber - from.DayNumber < MaxRosterDays;

    public static WebApplication MapBcMasterDataEndpoints(this WebApplication app)
    {
        app.MapGet("/api/employees/{employeeId:guid}/bc-card", async (
                Guid employeeId, ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, IBcCardGateway cards, CancellationToken ct) =>
            {
                if (!await Endpoints.Allows(auth, user, new EmployeeResource(employeeId), EmployeePrivileges.Read))
                {
                    return Results.Forbid();
                }

                return await CardAsync(employeeId, await Endpoints.Allows(auth, user, new EmployeeResource(employeeId), EmployeePrivileges.ReadPrivate), db, cards, ct);
            })
            .RequireAuthorization();

        app.MapGet("/api/me/bc-card", async (ClaimsPrincipal user, WorkforceDbContext db, IBcCardGateway cards, CancellationToken ct) =>
                user.EmployeeId() is { } me ? await CardAsync(me, includePrivate: true, db, cards, ct) : Results.Forbid())
            .RequireAuthorization(AppPolicies.Privilege(EmployeePrivileges.ReadOwn));

        app.MapGet("/api/stores/{storeId:guid}/roster", async (
                Guid storeId, DateOnly from, DateOnly to, ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, IRosterGateway rosters, CancellationToken ct) =>
            {
                if (!await Endpoints.Allows(auth, user, new StoreResource(storeId), RosterPrivileges.Read))
                {
                    return Results.Forbid();
                }

                if (!IsRosterPeriod(from, to))
                {
                    return Problem(StatusCodes.Status422UnprocessableEntity, "InvalidPeriod");
                }

                if (await db.Stores.AsNoTracking().Where(s => s.StoreId == storeId).Select(s => s.StoreNumber).FirstOrDefaultAsync(ct) is not { } number)
                {
                    return Problem(StatusCodes.Status404NotFound, "UnknownStore");
                }

                return await rosters.GetAsync(number, from, to, ct) switch
                {
                    BcLookup<IReadOnlyList<RosterEntry>>.Found found => Results.Ok(await ToDtosAsync(found.Value, db, ct)),
                    BcLookup<IReadOnlyList<RosterEntry>>.Unknown => Problem(StatusCodes.Status404NotFound, "NoWorkLocation"),
                    _ => Problem(StatusCodes.Status503ServiceUnavailable, "BcUnavailable"),
                };
            })
            .RequireAuthorization();

        return app;
    }

    private static async Task<IResult> CardAsync(Guid employeeId, bool includePrivate, WorkforceDbContext db, IBcCardGateway cards, CancellationToken ct)
    {
        var number = await db.People.AsNoTracking().Where(p => p.EmployeeId == employeeId).Select(p => p.PersonnelNumber).FirstOrDefaultAsync(ct);
        return string.IsNullOrEmpty(number)
            ? Problem(StatusCodes.Status404NotFound, "UnknownPerson")
            : await cards.GetAsync(number, ct) switch
            {
                BcLookup<BcPersonCard>.Found found => Results.Ok(includePrivate ? found.Value : found.Value with { Private = null }),
                BcLookup<BcPersonCard>.Unknown => Problem(StatusCodes.Status404NotFound, "UnknownPerson"),
                _ => Problem(StatusCodes.Status503ServiceUnavailable, "BcUnavailable"),
            };
    }

    internal static async Task<IReadOnlyList<RosterEntryDto>> ToDtosAsync(IReadOnlyList<RosterEntry> entries, WorkforceDbContext db, CancellationToken ct)
    {
        var numbers = entries.Select(e => e.PersonnelNumber).Distinct().ToList();
        var people = (await db.People.AsNoTracking().Where(p => p.PersonnelNumber != null && numbers.Contains(p.PersonnelNumber))
                .Select(p => new { PersonnelNumber = p.PersonnelNumber!, p.EmployeeId, p.Name }).ToListAsync(ct))
            .GroupBy(p => p.PersonnelNumber).ToDictionary(g => g.Key, g => g.First());
        return [.. entries.Select(e =>
        {
            var person = people.GetValueOrDefault(e.PersonnelNumber);
            return new RosterEntryDto(person?.EmployeeId, person?.Name ?? e.Name, e.Date, e.Unavailable, e.Start, e.End, e.EndsNextDay, e.Hours, e.WorkRole, e.WorkLocation, e.WorkLocationName);
        })];
    }

    private static IResult Problem(int status, string title) => Results.Problem(statusCode: status, title: title);
}
