using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;
using Workforce.Api;
using Workforce.Core.Employees;
using Workforce.Core.Rosters;
using Workforce.Infrastructure;
using static Workforce.Api.Tests.WorkforceApi;

namespace Workforce.Api.Tests;

/// <summary>Cards and rosters of BC: the reach and the private part are decided here.</summary>
public sealed class BcMasterDataEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Week = "?from=2027-01-04&to=2027-01-10";

    private sealed class FakeBc : IBcCardGateway, IRosterGateway
    {
        public List<string> Calls { get; } = [];
        public bool Down { get; set; }

        public Task<BcLookup<BcPersonCard>> GetAsync(string personnelNumber, CancellationToken cancellationToken)
        {
            Calls.Add("card " + personnelNumber);
            return Task.FromResult<BcLookup<BcPersonCard>>(Down ? new BcLookup<BcPersonCard>.Unavailable() : personnelNumber != "1001" ? new BcLookup<BcPersonCard>.Unknown() : new BcLookup<BcPersonCard>.Found(new(
                "1001", "Erika", "Mustermann", true, "Verkauf", null, null, null, new BcCodeName("SUED", "Region Süd"), null, [], null, null, false, true, null, null,
                new BcPrivateData(null, new DateOnly(1990, 2, 28), "Hauptstraße 1", null, null, null, null, null), new BcCashier("1001", null, "KASSE", false, []))));
        }

        public Task<BcLookup<IReadOnlyList<RosterEntry>>> GetAsync(string storeNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls.Add("roster " + storeNumber);
            return Task.FromResult<BcLookup<IReadOnlyList<RosterEntry>>>(Down ? new BcLookup<IReadOnlyList<RosterEntry>>.Unavailable() : storeNumber != "017" ? new BcLookup<IReadOnlyList<RosterEntry>>.Unknown() : new BcLookup<IReadOnlyList<RosterEntry>>.Found(
            [
                new RosterEntry("1001", "E. M.", from, false, new TimeOnly(18, 0), new TimeOnly(2, 0), true, 8, "Verkauf", "MUS"),
                new RosterEntry("9999", "Aus Hilfe", from, true, null, null, false, 0, null, null),
            ]));
        }

        public Task<BcLookup<IReadOnlyList<RosterEntry>>> GetForPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls.Add("people " + string.Join(',', personnelNumbers));
            return Task.FromResult<BcLookup<IReadOnlyList<RosterEntry>>>(Down ? new BcLookup<IReadOnlyList<RosterEntry>>.Unavailable() : new BcLookup<IReadOnlyList<RosterEntry>>.Found(AllStores(from)));
        }
    }

    private static IReadOnlyList<RosterEntry> AllStores(DateOnly from) =>
    [
        new("1001", "E. M.", from, false, new TimeOnly(8, 0), new TimeOnly(16, 0), false, 8, "Verkauf", "MUS", "Musterstadt"),
        new("1001", "E. M.", from.AddDays(1), false, new TimeOnly(8, 0), new TimeOnly(16, 0), false, 8, "Verkauf", "ULM", "Ulm"),
    ];

    private async Task<(WorkforceApi Api, FakeBc Bc)> StartAsync()
    {
        var bc = new FakeBc();
        var api = await WorkforceApi.StartAsync(postgres, s => s.AddScoped<IBcCardGateway>(_ => bc).AddScoped<IRosterGateway>(_ => bc));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkforceDbContext>();
        (await db.People.FindAsync(Erika))!.PersonnelNumber = "1001";
        (await db.People.FindAsync(Ben))!.PersonnelNumber = "1002";
        await db.SaveChangesAsync();
        return (api, bc);
    }

    private static string Card(Guid id) => $"/api/employees/{id}/bc-card";

    private static string Roster(Guid store, string period = Week) => $"/api/stores/{store}/roster{period}";

    [Fact]
    public async Task Private_data_are_only_for_their_own_privilege_and_the_person()
    {
        var (api, _) = await StartAsync();
        await using var _ = api;
        api.Grant(Max, new TestGrant(EmployeePrivileges.Read, [StoreA], [Erika, Ben]));

        var card = await api.GetAsync<BcPersonCard>(Card(Erika), Max);
        card.Region!.Name.ShouldBe("Region Süd");
        card.Private.ShouldBeNull();

        api.Grant(Max, new TestGrant(EmployeePrivileges.Read, [StoreA], [Erika]), new TestGrant(EmployeePrivileges.ReadPrivate, [StoreA], [Erika]));
        (await api.GetAsync<BcPersonCard>(Card(Erika), Max)).Private!.Street.ShouldBe("Hauptstraße 1");
        api.Grant(Erika, new TestGrant(EmployeePrivileges.ReadOwn));
        (await api.GetAsync<BcPersonCard>("/api/me/bc-card", Erika)).Private.ShouldNotBeNull();
    }

    [Fact]
    public async Task Outside_the_reach_bc_is_not_even_asked()
    {
        var (api, bc) = await StartAsync();
        await using var _ = api;
        api.Grant(Lena, new TestGrant(EmployeePrivileges.Read, [StoreB], [Lena]), new TestGrant(RosterPrivileges.Read, [StoreB], [Lena]));

        (await api.SendAsync(HttpMethod.Get, Card(Erika), Lena)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, Roster(StoreA), Lena)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, Roster(StoreA), Ben)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, Roster(StoreA), null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await api.SendAsync(HttpMethod.Get, "/api/me/bc-card", null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        bc.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_roster_names_known_people_from_the_own_copy()
    {
        var (api, _) = await StartAsync();
        await using var _ = api;
        api.Grant(Max, new TestGrant(RosterPrivileges.Read, [StoreA], [Erika]));

        var roster = await api.GetAsync<List<RosterEntryDto>>(Roster(StoreA), Max);

        roster.Select(r => (r.EmployeeId, r.Name, r.Unavailable, r.EndsNextDay)).ShouldBe([(Erika, "Erika Mustermann", false, true), (null, "Aus Hilfe", true, false)]);
        (await api.SendAsync(HttpMethod.Get, Roster(StoreA, "?from=2027-01-04&to=2027-01-03"), Max)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await api.SendAsync(HttpMethod.Get, Roster(StoreA, "?from=2027-01-04&to=2027-02-15"), Max)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Mixed_rosters_are_created_changed_shown_and_deleted()
    {
        var (api, bc) = await StartAsync();
        await using var _ = api;
        api.Grant(Hanna, TestGrant.Everywhere(RosterPrivileges.ManageMixed), TestGrant.Everywhere(RosterPrivileges.ReadMixed));
        async Task<(HttpStatusCode Status, string? Title)> Send(HttpMethod method, string path, object? body = null)
        {
            var response = await api.SendAsync(method, path, Hanna, body);
            return (response.StatusCode, response.IsSuccessStatusCode ? null : (await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Title);
        }

        (await api.GetAsync<List<MixedRosterPersonDto>>("/api/mixed-rosters/people?query=1002", Hanna)).ShouldHaveSingleItem().EmployeeId.ShouldBe(Ben);
        (await Send(HttpMethod.Post, "/api/mixed-rosters", new SaveMixedRosterRequest(" Springerplan ", [Erika, Ben, Erika]))).Status.ShouldBe(HttpStatusCode.OK);
        var roster = (await api.GetAsync<List<MixedRosterDto>>("/api/mixed-rosters", Hanna)).ShouldHaveSingleItem();
        roster.Name.ShouldBe("Springerplan");
        roster.People.Select(p => p.EmployeeId).ShouldBe([Ben, Erika]);

        var plan = await api.GetAsync<MixedRosterPlanDto>($"/api/mixed-rosters/{roster.Id}/roster{Week}", Hanna);
        plan.People.Count.ShouldBe(2); // Ben has no shift and is there all the same
        plan.Entries.Select(e => (e.EmployeeId, e.WorkLocationName)).ShouldBe([(Erika, "Musterstadt"), (Erika, "Ulm")]);
        bc.Calls.ShouldBe(["people 1002,1001"]);

        (await Send(HttpMethod.Post, "/api/mixed-rosters", new SaveMixedRosterRequest("SPRINGERPLAN", []))).ShouldBe((HttpStatusCode.Conflict, "DuplicateName"));
        (await Send(HttpMethod.Post, "/api/mixed-rosters", new SaveMixedRosterRequest(" ", []))).ShouldBe((HttpStatusCode.UnprocessableEntity, "InvalidName"));
        (await Send(HttpMethod.Post, "/api/mixed-rosters", new SaveMixedRosterRequest("Fremd", [Guid.NewGuid()]))).ShouldBe((HttpStatusCode.UnprocessableEntity, "UnknownPerson"));
        (await Send(HttpMethod.Post, "/api/mixed-rosters", new SaveMixedRosterRequest("Viele", [.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())]))).ShouldBe((HttpStatusCode.UnprocessableEntity, "TooManyPeople"));

        (await Send(HttpMethod.Put, $"/api/mixed-rosters/{roster.Id}", new SaveMixedRosterRequest("Springer Süd", [Ben, Max]))).Status.ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync<List<MixedRosterDto>>("/api/mixed-rosters", Hanna)).Single().People.Select(p => p.EmployeeId).ShouldBe([Ben, Max]);
        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Ben));
        (await api.GetAsync<List<MixedRosterDto>>("/api/mixed-rosters", Hanna)).Single().People.Select(p => p.EmployeeId).ShouldBe([Max]);

        (await Send(HttpMethod.Delete, $"/api/mixed-rosters/{roster.Id}")).Status.ShouldBe(HttpStatusCode.NoContent);
        (await Send(HttpMethod.Delete, $"/api/mixed-rosters/{roster.Id}")).ShouldBe((HttpStatusCode.NotFound, "UnknownMixedRoster"));
        (await Send(HttpMethod.Get, $"/api/mixed-rosters/{roster.Id}/roster{Week}")).ShouldBe((HttpStatusCode.NotFound, "UnknownMixedRoster"));
    }

    [Fact]
    public async Task Mixed_rosters_need_their_own_privileges()
    {
        var (api, bc) = await StartAsync();
        await using var _ = api;
        api.Grant(Max, new TestGrant(RosterPrivileges.Read, [StoreA], [Erika])); // a store roster does not open the mixed ones
        api.Grant(Lena, TestGrant.Everywhere(RosterPrivileges.ReadMixed));
        var id = Guid.NewGuid();

        foreach (var (method, path, person) in new[]
                 {
                     (HttpMethod.Get, "/api/mixed-rosters", Max),
                     (HttpMethod.Get, $"/api/mixed-rosters/{id}/roster{Week}", Max),
                     (HttpMethod.Get, "/api/mixed-rosters/people?query=erika", Lena),
                     (HttpMethod.Delete, $"/api/mixed-rosters/{id}", Lena),
                 })
        {
            (await api.SendAsync(method, path, person)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, path);
            (await api.SendAsync(method, path, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized, path);
        }

        var body = new SaveMixedRosterRequest("Springerplan", [Erika]);
        (await api.SendAsync(HttpMethod.Post, "/api/mixed-rosters", Lena, body)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Put, $"/api/mixed-rosters/{id}", Lena, body)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, "/api/mixed-rosters", Lena)).StatusCode.ShouldBe(HttpStatusCode.OK);
        bc.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Unknown_and_unreachable_are_told_apart()
    {
        var (api, bc) = await StartAsync();
        await using var _ = api;
        api.Grant(Hanna, TestGrant.Everywhere(EmployeePrivileges.Read), TestGrant.Everywhere(RosterPrivileges.Read));

        async Task<(HttpStatusCode, string?)> Ask(string path)
        {
            var response = await api.SendAsync(HttpMethod.Get, path, Hanna);
            return (response.StatusCode, (await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Title);
        }

        (await Ask(Card(Ben))).ShouldBe((HttpStatusCode.NotFound, "UnknownPerson"));
        (await Ask(Roster(StoreB))).ShouldBe((HttpStatusCode.NotFound, "NoWorkLocation"));
        bc.Down = true;
        (await Ask(Card(Erika))).ShouldBe((HttpStatusCode.ServiceUnavailable, "BcUnavailable"));
        (await Ask(Roster(StoreA))).ShouldBe((HttpStatusCode.ServiceUnavailable, "BcUnavailable"));
    }
}
