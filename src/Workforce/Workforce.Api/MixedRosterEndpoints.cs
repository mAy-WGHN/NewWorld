using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shared.Authorization;
using Workforce.Core.Employees;
using Workforce.Core.Rosters;
using Workforce.Infrastructure;

namespace Workforce.Api;

public sealed record SaveMixedRosterRequest(string? Name, IReadOnlyList<Guid>? EmployeeIds);

public sealed record MixedRosterPersonDto(Guid EmployeeId, string? PersonnelNumber, string Name, DateOnly? ExitDate);

public sealed record MixedRosterDto(Guid Id, string Name, IReadOnlyList<MixedRosterPersonDto> People);

/// <summary>Everybody of the selection, also without a shift, and the released entries of all their stores.</summary>
public sealed record MixedRosterPlanDto(IReadOnlyList<MixedRosterPersonDto> People, IReadOnlyList<RosterEntryDto> Entries);

/// <summary>
/// Mixed rosters ("Mischpläne"): named selections of people across stores, maintained with <c>schedule:manage-mixed</c> and shown with
/// <c>schedule:read-mixed</c>. Both are not limited to stores, because the people work in any of them.
/// </summary>
public static class MixedRosterEndpoints
{
    private const int MaxHits = 20;

    public static WebApplication MapMixedRosterEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/mixed-rosters");

        group.MapGet("", async (ClaimsPrincipal user, IAuthorizationService auth, WorkforceDbContext db, CancellationToken ct) =>
            {
                if (!await Endpoints.Allows(auth, user, new object(), RosterPrivileges.ReadMixed) && !await Endpoints.Allows(auth, user, new object(), RosterPrivileges.ManageMixed))
                {
                    return Results.Forbid();
                }

                var rosters = await db.MixedRosters.AsNoTracking().Include(r => r.Members).OrderBy(r => r.NameKey).ToListAsync(ct);
                var people = await PeopleAsync(db, rosters.SelectMany(r => r.Members), ct);
                return Results.Ok(rosters.Select(r => ToDto(r, people)));
            })
            .RequireAuthorization();

        group.MapGet("/{id:guid}/roster", async (Guid id, DateOnly from, DateOnly to, WorkforceDbContext db, IRosterGateway rosters, CancellationToken ct) =>
            {
                if (!BcMasterDataEndpoints.IsRosterPeriod(from, to))
                {
                    return Problem(StatusCodes.Status422UnprocessableEntity, "InvalidPeriod");
                }

                if (await db.MixedRosters.AsNoTracking().Include(r => r.Members).FirstOrDefaultAsync(r => r.Id == id, ct) is not { } roster)
                {
                    return Problem(StatusCodes.Status404NotFound, "UnknownMixedRoster");
                }

                var people = ToDto(roster, await PeopleAsync(db, roster.Members, ct)).People;
                var numbers = people.Select(p => p.PersonnelNumber).OfType<string>().Where(n => n.Length > 0).ToList();
                if (numbers.Count == 0)
                {
                    return Results.Ok(new MixedRosterPlanDto(people, []));
                }

                return await rosters.GetForPeopleAsync(numbers, from, to, ct) is BcLookup<IReadOnlyList<RosterEntry>>.Found found
                    ? Results.Ok(new MixedRosterPlanDto(people, await BcMasterDataEndpoints.ToDtosAsync(found.Value, db, ct)))
                    : Problem(StatusCodes.Status503ServiceUnavailable, "BcUnavailable");
            })
            .RequireAuthorization(AppPolicies.Privilege(RosterPrivileges.ReadMixed));

        var manage = group.MapGroup("").RequireAuthorization(AppPolicies.Privilege(RosterPrivileges.ManageMixed));

        manage.MapGet("/people", async (string? query, WorkforceDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var words = PeopleEndpoints.SearchWords(query);
            if (words.Sum(w => w.Length) < 2)
            {
                return Problem(StatusCodes.Status422UnprocessableEntity, "QueryTooShort");
            }

            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            return Results.Ok(await PeopleEndpoints.Matching(db.People.AsNoTracking(), words)
                .Where(p => p.PersonnelNumber != null && (p.ExitDate == null || p.ExitDate >= today))
                .OrderBy(p => p.Name).ThenBy(p => p.PersonnelNumber).Take(MaxHits)
                .Select(p => new MixedRosterPersonDto(p.EmployeeId, p.PersonnelNumber, p.Name, p.ExitDate)).ToListAsync(ct));
        });

        manage.MapPost("", (SaveMixedRosterRequest request, WorkforceDbContext db, CancellationToken ct) => SaveAsync(null, request, db, ct));
        manage.MapPut("/{id:guid}", (Guid id, SaveMixedRosterRequest request, WorkforceDbContext db, CancellationToken ct) => SaveAsync(id, request, db, ct));
        manage.MapDelete("/{id:guid}", async (Guid id, WorkforceDbContext db, CancellationToken ct) =>
        {
            if (await db.MixedRosters.Include(r => r.Members).FirstOrDefaultAsync(r => r.Id == id, ct) is not { } roster)
            {
                return Problem(StatusCodes.Status404NotFound, "UnknownMixedRoster");
            }

            db.MixedRosters.Remove(roster);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        return app;
    }

    private static async Task<IResult> SaveAsync(Guid? id, SaveMixedRosterRequest request, WorkforceDbContext db, CancellationToken ct)
    {
        var roster = id is { } existing
            ? await db.MixedRosters.Include(r => r.Members).FirstOrDefaultAsync(r => r.Id == existing, ct)
            : new MixedRoster();
        if (roster is null)
        {
            return Problem(StatusCodes.Status404NotFound, "UnknownMixedRoster");
        }

        if (roster.Change(request.Name, request.EmployeeIds ?? []) is { } error)
        {
            return Problem(StatusCodes.Status422UnprocessableEntity, error.ToString());
        }

        var people = await PeopleAsync(db, roster.Members, ct);
        if (people.Count != roster.Members.Count)
        {
            return Problem(StatusCodes.Status422UnprocessableEntity, nameof(MixedRosterError.UnknownPerson));
        }

        if (id is null)
        {
            db.MixedRosters.Add(roster);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(StatusCodes.Status409Conflict, nameof(MixedRosterError.DuplicateName));
        }

        return Results.Ok(ToDto(roster, people));
    }

    private static async Task<Dictionary<Guid, MixedRosterPersonDto>> PeopleAsync(WorkforceDbContext db, IEnumerable<MixedRosterMember> members, CancellationToken ct)
    {
        var ids = members.Select(m => m.EmployeeId).Distinct().ToList();
        return await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId))
            .Select(p => new MixedRosterPersonDto(p.EmployeeId, p.PersonnelNumber, p.Name, p.ExitDate)).ToDictionaryAsync(p => p.EmployeeId, ct);
    }

    private static MixedRosterDto ToDto(MixedRoster roster, Dictionary<Guid, MixedRosterPersonDto> people) =>
        new(roster.Id, roster.Name, [.. roster.Members.Where(m => people.ContainsKey(m.EmployeeId)).Select(m => people[m.EmployeeId]).OrderBy(p => p.Name, StringComparer.CurrentCulture)]);

    private static IResult Problem(int status, string title) => Results.Problem(statusCode: status, title: title);
}
