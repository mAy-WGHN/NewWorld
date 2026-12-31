using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;
using Workforce.Api;
using Workforce.Core.Absences;
using Workforce.Infrastructure;
using static Workforce.Api.Tests.WorkforceApi;

namespace Workforce.Api.Tests;

/// <summary>Two steps: the supervisor of BC, then HR, which sees everything and may also decide first.</summary>
public sealed class VacationApprovalEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Me = "1001";
    private const string At = "2026-12-01T08:15:30.123Z";

    private sealed class FakeApprovals(IReadOnlyList<BcApprovalRequest> requests, VacationApprovalResult? decision) : IVacationApprovalGateway
    {
        public List<string> Calls { get; } = [];

        public Task<VacationApprovalResult> GetAsync(string? supervisorNumber, DateOnly from, CancellationToken cancellationToken)
        {
            Calls.Add("list " + (supervisorNumber ?? "all"));
            return Task.FromResult<VacationApprovalResult>(new VacationApprovalResult.Ok(requests));
        }

        public Task<VacationApprovalResult> DecideAsync(
            string approverNumber, Guid requestId, string requestedAt, VacationApprovalStep step, bool approve, string? reason, CancellationToken cancellationToken)
        {
            Calls.Add($"{step} {approverNumber} {approve} {reason}".TrimEnd());
            return Task.FromResult(decision ?? new VacationApprovalResult.Ok([]));
        }
    }

    private static BcApprovalRequest Request(string number, string? supervisor, string status) => new(
        Guid.CreateVersion7(), At, number, "Person " + number, "HO", supervisor, null, false, status, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 5), 5, null, null, null, null, null);

    private static readonly BcApprovalRequest[] AllRequests =
    [
        Request("2001", Me, "requested"),
        Request("2002", "3000", "requested"),
        Request("2003", "3000", "supervisorApproved"),
        Request("2004", Me, "approved"),
        Request(Me, "3000", "supervisorApproved"),
    ];

    private async Task<(WorkforceApi Api, FakeApprovals Bc)> StartAsync(VacationApprovalResult? decision = null, params string[] privileges)
    {
        var bc = new FakeApprovals(AllRequests, decision);
        var api = await WorkforceApi.StartAsync(postgres, s => s.AddScoped<IVacationApprovalGateway>(_ => bc));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkforceDbContext>();
        (await db.People.FindAsync(Erika))!.PersonnelNumber = Me;
        await db.SaveChangesAsync();
        api.Grant(Erika, [.. privileges.Select(p => new TestGrant(p))]);
        return (api, bc);
    }

    private static string Decision(Guid? id = null) => $"/api/vacation-approvals/{id ?? AllRequests[0].Id}/decision";

    [Fact]
    public async Task A_supervisor_asks_bc_only_for_the_own_team_and_never_decides_finally()
    {
        var (api, bc) = await StartAsync(null, AbsencePrivileges.Approve);
        await using var _ = api;

        var list = await api.GetAsync<VacationApprovalsDto>("/api/vacation-approvals", Erika);

        bc.Calls.ShouldBe(["list 1001"]);
        list.Everybody.ShouldBeFalse();
        list.Requests.ShouldAllBe(r => !r.CanDecideAsHumanResources);
        list.Requests.Where(r => r.CanDecideAsSupervisor).Select(r => r.Request.PersonnelNumber).ShouldBe(["2001"]);
        (await api.SendAsync(HttpMethod.Post, Decision(), Erika, new VacationDecisionBody(At, "HumanResources", true, null))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        bc.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Hr_sees_every_state_and_may_decide_without_the_supervisor_but_not_the_own_request()
    {
        var (api, bc) = await StartAsync(null, AbsencePrivileges.ApproveFinal);
        await using var _ = api;

        var list = await api.GetAsync<VacationApprovalsDto>("/api/vacation-approvals", Erika);

        bc.Calls.ShouldBe(["list all"]);
        list.Everybody.ShouldBeTrue();
        list.Requests.Count.ShouldBe(5);
        list.Requests.Where(r => r.CanDecideAsHumanResources).Select(r => r.Request.PersonnelNumber).ShouldBe(["2001", "2002", "2003"], ignoreOrder: true);
        list.Requests.Where(r => r.Waiting).Select(r => r.Request.PersonnelNumber).ShouldBe(["2003"]);
        list.Requests.Single(r => r.Request.PersonnelNumber == Me).EmployeeId.ShouldBe(Erika);

        (await api.SendAsync(HttpMethod.Post, Decision(), Erika, new VacationDecisionBody(At, "HumanResources", true, "ignored"))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.SendAsync(HttpMethod.Post, Decision(), Erika, new VacationDecisionBody(At, "Supervisor", true, null))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        bc.Calls.ShouldBe(["list all", "HumanResources 1001 True"]);
    }

    [Fact]
    public async Task The_count_has_only_what_waits_for_this_person()
    {
        var (api, _) = await StartAsync(null, AbsencePrivileges.Approve, AbsencePrivileges.ApproveFinal);
        await using var __ = api;

        (await api.GetAsync<VacationApprovalCountDto>("/api/vacation-approvals/count", Erika)).Waiting.ShouldBe(2);
    }

    [Fact]
    public async Task Without_a_privilege_nothing_reaches_bc()
    {
        var (api, bc) = await StartAsync(null, AbsencePrivileges.ReadOwn);
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Get, "/api/vacation-approvals", Erika)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, "/api/vacation-approvals/count", Erika)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Post, Decision(), Erika, new VacationDecisionBody(At, "Supervisor", true, null))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        bc.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_a_known_step()
    {
        var (api, bc) = await StartAsync(null, AbsencePrivileges.Approve);
        await using var _ = api;

        foreach (var body in new VacationDecisionBody[] { new(At, "Supervisor", false, " "), new(At, "Supervisor", false, new string('x', 251)), new(At, "Boss", true, null), new(null, "Supervisor", true, null) })
        {
            (await api.SendAsync(HttpMethod.Post, Decision(), Erika, body)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        bc.Calls.ShouldBeEmpty();
        (await api.SendAsync(HttpMethod.Post, Decision(), Erika, new VacationDecisionBody(At, "Supervisor", false, " Inventur "))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        bc.Calls.ShouldBe(["Supervisor 1001 False Inventur"]);
    }

    [Theory]
    [InlineData("NotFound", HttpStatusCode.NotFound)]
    [InlineData("NotResponsible", HttpStatusCode.Forbidden)]
    [InlineData("AlreadyDecided", HttpStatusCode.Conflict)]
    [InlineData(null, HttpStatusCode.ServiceUnavailable)]
    public async Task A_refusal_of_bc_keeps_its_reason(string? reason, HttpStatusCode expected)
    {
        var (api, _) = await StartAsync(reason is null ? new VacationApprovalResult.Unavailable() : new VacationApprovalResult.Refused(reason), AbsencePrivileges.Approve);
        await using var __ = api;

        using var response = await api.SendAsync(HttpMethod.Post, Decision(), Erika, new VacationDecisionBody(At, "Supervisor", true, null));

        response.StatusCode.ShouldBe(expected);
        (await response.Content.ReadAsStringAsync()).ShouldContain(reason ?? "BcUnavailable");
    }
}
