using System.Net;
using Shared.Testing;
using Shouldly;
using Workforce.Api;
using Workforce.Core.Absences;
using static Workforce.Api.Tests.WorkforceApi;

namespace Workforce.Api.Tests;

public sealed class SickOverviewEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Url = "/api/sick-overview?from=2026-11-01&to=2026-11-30";

    private static ReportSickRequest Sick(int from, int to, string kind = "First") => new(new DateOnly(2026, 11, from), new DateOnly(2026, 11, to), kind);

    [Fact]
    public async Task A_district_manager_sees_name_and_period_of_the_sick_people_in_reach_only()
    {
        await using var api = await StartAsync(postgres);
        api.Grant(Sven, new TestGrant(AbsencePrivileges.ReadSickOverview, [StoreA], []));
        await api.PostAbsenceAsync($"/api/employees/{Erika}/absences/sick", Hanna, Sick(2, 4));
        await api.PostAbsenceAsync($"/api/employees/{Erika}/absences/sick", Hanna, Sick(5, 6, "FollowUp"));
        await api.PostAbsenceAsync($"/api/employees/{Lena}/absences/sick", Hanna, Sick(2, 4));

        var rows = await api.GetAsync<List<SickPeriodDto>>(Url, Sven);

        rows.ShouldBe([new SickPeriodDto("Erika Mustermann", new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 6))]);
        (await api.GetAsync<List<SickPeriodDto>>(Url, Hanna)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_vacation_is_not_listed_and_a_period_outside_the_window_neither()
    {
        await using var api = await StartAsync(postgres);
        await api.SetEntitlementAsync(Erika, 2026, 30);
        await api.PostAbsenceAsync("/api/me/absences/vacation", Erika, new RequestVacationRequest(new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 10)));
        await api.PostAbsenceAsync($"/api/employees/{Ben}/absences/sick", Hanna, new ReportSickRequest(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2), "First"));

        (await api.GetAsync<List<SickPeriodDto>>(Url, Hanna)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_the_privilege_nobody_sees_the_list_and_a_long_window_is_refused()
    {
        await using var api = await StartAsync(postgres);

        // Also the store manager with the reason privilege and the colleague need the separate right.
        foreach (var person in new[] { Erika, Ben, Max })
        {
            (await api.SendAsync(HttpMethod.Get, Url, person)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        (await api.SendAsync(HttpMethod.Get, Url, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await api.SendAsync(HttpMethod.Get, "/api/sick-overview?from=2026-01-01&to=2027-06-01", Hanna)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await api.SendAsync(HttpMethod.Get, "/api/sick-overview?from=2026-11-05&to=2026-11-01", Hanna)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }
}
