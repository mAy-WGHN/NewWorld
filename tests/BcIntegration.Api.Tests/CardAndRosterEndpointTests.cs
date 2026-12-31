using System.Net;
using System.Net.Http.Json;
using BcIntegration.Core.MasterData;
using BcIntegration.Core.Roster;
using BcIntegration.Infrastructure;
using BcIntegration.Infrastructure.MasterData;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;

namespace BcIntegration.Api.Tests;

public sealed class CardAndRosterEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Roster = "/internal/stores/F017/roster?from=2027-01-04&to=2027-01-10";

    private sealed class FakeRoster : IBcRosterSource
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<BcRosterRecord>> GetEntriesAsync(IReadOnlyList<string> workLocations, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<BcRosterRecord>>([new("10042", "Erika Mustermann", from, "MUS", null, 8, new TimeOnly(8, 0), new TimeOnly(16, 0), false, false, true, true, false)]);
        }

        public Task<IReadOnlyList<BcRosterRecord>> GetEntriesOfPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            GetEntriesAsync(personnelNumbers, from, to, cancellationToken);
    }

    private static async Task<HttpStatusCode> AskForPeople(HttpClient client, string? role, params string[] numbers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/roster/people") { Content = JsonContent.Create(new { personnelNumbers = numbers, from = "2027-01-04", to = "2027-01-10" }) };
        if (role is not null)
        {
            request.AsService(role);
        }

        return (await client.SendAsync(request)).StatusCode;
    }

    private async Task<(BcIntegrationApiFactory Api, HttpClient Client, FakeRoster Roster)> StartAsync()
    {
        var roster = new FakeRoster();
        var api = new BcIntegrationApiFactory(await postgres.CreateDatabaseAsync(), s => s.AddScoped<IBcRosterSource>(_ => roster));
        var client = api.CreateClient();
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BcIntegrationDbContext>();
        db.BcRecords.AddRange(
            new BcRecordRow { Kind = nameof(BcRecordKind.WorkLocation), BcSystemId = Guid.NewGuid(), Key = "MUS", Data = """{"code":"MUS","storeNo":"F017"}""" },
            new BcRecordRow { Kind = nameof(BcRecordKind.EmployeeCard), BcSystemId = Guid.NewGuid(), Key = "10042", PersonnelNumber = "10042", Data = """{"no":"10042","firstName":"Erika","lastName":"Mustermann","active":true}""" });
        await db.SaveChangesAsync();
        return (api, client, roster);
    }

    private static Task<HttpResponseMessage> Get(HttpClient client, string path, string? role)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role is not null)
        {
            request.AsService(role);
        }

        return client.SendAsync(request);
    }

    [Fact]
    public async Task Card_and_roster_are_delivered_and_unknown_ones_say_what_is_missing()
    {
        var (api, client, _) = await StartAsync();
        await using var _ = api;

        (await (await Get(client, "/internal/employees/10042/card", BcIntegrationRoles.CardsRead)).Content.ReadFromJsonAsync<BcPersonCard>())!.LastName.ShouldBe("Mustermann");
        (await (await Get(client, Roster, BcIntegrationRoles.RosterRead)).Content.ReadFromJsonAsync<List<RosterEntry>>())!.Count.ShouldBe(1);
        (await AskForPeople(client, BcIntegrationRoles.RosterRead, "10042")).ShouldBe(HttpStatusCode.OK);
        (await AskForPeople(client, BcIntegrationRoles.RosterRead)).ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AskForPeople(client, BcIntegrationRoles.RosterRead, "1' or '1")).ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await Get(client, "/internal/employees/99999/card", BcIntegrationRoles.CardsRead)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Get(client, Roster.Replace("F017", "F099"), BcIntegrationRoles.RosterRead)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Get(client, "/internal/stores/F017/roster?from=2027-01-04&to=2027-06-10", BcIntegrationRoles.RosterRead)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await Get(client, "/internal/stores/F017/roster?from=2027-01-04&to=2027-01-03", BcIntegrationRoles.RosterRead)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(BcIntegrationRoles.VacationUse, HttpStatusCode.Forbidden)]
    public async Task Without_the_own_role_there_is_nothing(string? role, HttpStatusCode expected)
    {
        var (api, client, roster) = await StartAsync();
        await using var _ = api;

        (await Get(client, "/internal/employees/10042/card", role)).StatusCode.ShouldBe(expected);
        (await Get(client, Roster, role)).StatusCode.ShouldBe(expected);
        (await AskForPeople(client, role, "10042")).ShouldBe(expected);
        roster.Calls.ShouldBe(0);
    }
}
