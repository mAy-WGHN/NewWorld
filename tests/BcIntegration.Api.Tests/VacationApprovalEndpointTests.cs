using System.Net;
using System.Net.Http.Json;
using BcIntegration.Core.Vacation;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;

namespace BcIntegration.Api.Tests;

public sealed class VacationApprovalEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeApprovals(BcVacationRefusal? refusal = null) : IBcVacationApprovals
    {
        public List<string> Calls { get; } = [];

        public Task<IReadOnlyList<BcVacationApproval>> GetRequestsAsync(string? supervisorNumber, DateOnly from, CancellationToken cancellationToken)
        {
            Calls.Add($"list {supervisorNumber ?? "all"} {from:yyyy-MM-dd}");
            return Task.FromResult<IReadOnlyList<BcVacationApproval>>([]);
        }

        public Task<BcVacationRefusal?> DecideAsync(BcVacationDecision decision, CancellationToken cancellationToken)
        {
            Calls.Add($"{decision.Step} {decision.ApproverNumber} {decision.Approve} {decision.Reason}");
            return Task.FromResult(refusal);
        }
    }

    private static readonly VacationDecisionRequest Approve = new(Guid.CreateVersion7(), "2026-12-01T08:15:30.123Z", "HumanResources", true, null);

    private async Task<(BcIntegrationApiFactory Api, HttpClient Client)> StartAsync(FakeApprovals approvals)
    {
        var api = new BcIntegrationApiFactory(await postgres.CreateDatabaseAsync(), s => s.AddScoped<IBcVacationApprovals>(_ => approvals));
        return (api, api.CreateClient());
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object? body = null, string? role = BcIntegrationRoles.VacationApprove)
    {
        var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (role is not null)
        {
            request.AsService(role);
        }

        return client.SendAsync(request);
    }

    [Fact]
    public async Task Lists_and_decisions_reach_bc_with_the_step()
    {
        var approvals = new FakeApprovals();
        var (api, client) = await StartAsync(approvals);
        await using var _ = api;

        (await Send(client, HttpMethod.Get, "/internal/vacation-approvals?from=2026-10-02")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(client, HttpMethod.Get, "/internal/employees/10043/team-vacation-approvals?from=2026-10-02")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(client, HttpMethod.Post, "/internal/employees/10044/vacation-decisions", Approve)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Send(client, HttpMethod.Post, "/internal/employees/10043/vacation-decisions", Approve with { Step = "Supervisor", Approve = false, Reason = " Inventur " })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        approvals.Calls.ShouldBe(["list all 2026-10-02", "list 10043 2026-10-02", "HumanResources 10044 True ", "Supervisor 10043 False Inventur"]);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(BcIntegrationRoles.VacationUse, HttpStatusCode.Forbidden)]
    public async Task Without_the_own_role_nothing_reaches_bc(string? role, HttpStatusCode expected)
    {
        var approvals = new FakeApprovals();
        var (api, client) = await StartAsync(approvals);
        await using var _ = api;

        (await Send(client, HttpMethod.Get, "/internal/vacation-approvals?from=2026-10-02", role: role)).StatusCode.ShouldBe(expected);
        (await Send(client, HttpMethod.Get, "/internal/employees/10043/team-vacation-approvals?from=2026-10-02", role: role)).StatusCode.ShouldBe(expected);
        (await Send(client, HttpMethod.Post, "/internal/employees/10044/vacation-decisions", Approve, role)).StatusCode.ShouldBe(expected);

        approvals.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_incomplete_decision_is_not_sent()
    {
        var approvals = new FakeApprovals();
        var (api, client) = await StartAsync(approvals);
        await using var _ = api;

        foreach (var body in new[] { Approve with { Step = "Boss" }, Approve with { Step = "Unknown" }, Approve with { Approve = false }, Approve with { RequestedAt = "" }, Approve with { RequestId = Guid.Empty } })
        {
            (await Send(client, HttpMethod.Post, "/internal/employees/10044/vacation-decisions", body)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        approvals.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(BcVacationRefusal.NotFound, HttpStatusCode.NotFound)]
    [InlineData(BcVacationRefusal.AlreadyDecided, HttpStatusCode.Conflict)]
    public async Task A_refusal_of_bc_keeps_its_reason(BcVacationRefusal refusal, HttpStatusCode expected)
    {
        var (api, client) = await StartAsync(new FakeApprovals(refusal));
        await using var _ = api;

        using var response = await Send(client, HttpMethod.Post, "/internal/employees/10044/vacation-decisions", Approve);

        response.StatusCode.ShouldBe(expected);
        (await response.Content.ReadAsStringAsync()).ShouldContain(refusal.ToString());
    }
}
