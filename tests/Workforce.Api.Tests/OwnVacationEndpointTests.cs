using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;
using Workforce.Api;
using Workforce.Core.Absences;
using Workforce.Infrastructure;
using static Workforce.Api.Tests.WorkforceApi;

namespace Workforce.Api.Tests;

/// <summary>The vacation of BC is for the signed-in person only; the personnel number never comes from the request.</summary>
public sealed class OwnVacationEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeDesk(Func<OwnVacationResult> answer) : IOwnVacationGateway
    {
        public List<string> Calls { get; } = [];

        public Task<OwnVacationResult> GetAsync(string personnelNumber, CancellationToken cancellationToken)
        {
            Calls.Add("get " + personnelNumber);
            return Task.FromResult(answer());
        }

        public Task<OwnVacationResult> RequestAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls.Add($"request {personnelNumber} {from:yyyy-MM-dd} {to:yyyy-MM-dd}");
            return Task.FromResult(answer());
        }
    }

    private static readonly BcVacationBody Period = new(new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 3));

    private async Task<(WorkforceApi Api, FakeDesk Desk)> StartAsync(Func<OwnVacationResult> answer)
    {
        var desk = new FakeDesk(answer);
        var api = await WorkforceApi.StartAsync(postgres, s => s.AddScoped<IOwnVacationGateway>(_ => desk));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkforceDbContext>();
        (await db.People.FindAsync(Erika))!.PersonnelNumber = "1001";
        await db.SaveChangesAsync();
        api.Grant(Erika, new TestGrant(AbsencePrivileges.ReadOwn), new TestGrant(AbsencePrivileges.CreateOwn));
        return (api, desk);
    }

    [Fact]
    public async Task The_person_reads_and_requests_under_their_own_number()
    {
        var vacation = new OwnVacation(new BcBalance(30, 0, 0, 1, 0, 29), []);
        var (api, desk) = await StartAsync(() => new OwnVacationResult.Ok(vacation));
        await using var _ = api;

        (await api.GetAsync<OwnVacation>("/api/me/bc-vacation", Erika)).Balance.Remaining.ShouldBe(29);
        (await api.SendAsync(HttpMethod.Post, "/api/me/bc-vacation/requests", Erika, Period)).IsSuccessStatusCode.ShouldBeTrue();

        desk.Calls.ShouldBe(["get 1001", "request 1001 2027-02-01 2027-02-03"]);
    }

    [Fact]
    public async Task Without_the_privilege_and_for_a_backwards_period_nothing_reaches_bc()
    {
        var (api, desk) = await StartAsync(() => new OwnVacationResult.Ok());
        await using var _ = api;
        var nobody = Guid.CreateVersion7();

        (await api.SendAsync(HttpMethod.Get, "/api/me/bc-vacation", nobody)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Post, "/api/me/bc-vacation/requests", nobody, Period)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Post, "/api/me/bc-vacation/requests", Erika, new BcVacationBody(Period.To, Period.From))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        desk.Calls.ShouldBeEmpty();
    }
}
