using System.Net;
using System.Net.Http.Json;
using BcIntegration.Api;
using BcIntegration.Core.Errors;
using BcIntegration.Core.Vacation;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;

namespace BcIntegration.Api.Tests;

public sealed class VacationEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeSource(bool known = true, bool outage = false) : IBcVacationSource
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<BcVacationAccount>?> GetAccountsAsync(string personnelNumber, CancellationToken cancellationToken)
        {
            Calls++;
            return outage ? throw new BcTransientFailureException("Http500") : Task.FromResult<IReadOnlyList<BcVacationAccount>?>(known ? [Account] : null);
        }

        public Task<IReadOnlyList<BcVacationRequest>?> GetRequestsAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls++;
            Range = (from, to);
            return outage ? throw new BcTransientFailureException("Http500") : Task.FromResult<IReadOnlyList<BcVacationRequest>?>(known ? [Request] : null);
        }

        public (DateOnly From, DateOnly To) Range { get; private set; }
    }

    private static readonly BcVacationAccount Account = new(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 30m, 2m, 1m, 12m, 3m, 18m);
    private static readonly BcVacationRequest Request = new("URLAUB", new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 23), 3m, false, "Requested", null, null);

    private async Task<(BcIntegrationApiFactory Api, HttpClient Client, FakeSource Source)> StartAsync(FakeSource source)
    {
        var api = new BcIntegrationApiFactory(await postgres.CreateDatabaseAsync(), s => s.AddScoped<IBcVacationSource>(_ => source));
        return (api, api.CreateClient(), source);
    }

    private static Task<HttpResponseMessage> Get(HttpClient client, Func<HttpRequestMessage, HttpRequestMessage>? identity, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        identity?.Invoke(request);
        return client.SendAsync(request);
    }

    private static Func<HttpRequestMessage, HttpRequestMessage> Reader => r => r.AsService(BcIntegrationRoles.VacationRead);

    [Fact]
    public async Task Caller_with_the_role_gets_accounts_and_the_requests_of_the_whole_year()
    {
        var (api, client, source) = await StartAsync(new FakeSource());
        await using var _ = api;

        using var accounts = await Get(client, Reader, "/internal/employees/10042/vacation-accounts");
        using var requests = await Get(client, Reader, "/internal/employees/10042/vacation-requests?year=2026");

        accounts.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await accounts.Content.ReadFromJsonAsync<VacationAccountsResponse>())!.Accounts.ShouldBe([Account]);
        requests.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await requests.Content.ReadFromJsonAsync<VacationRequestsResponse>())!.Requests.ShouldBe([Request]);
        source.Range.ShouldBe((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
    }

    [Theory]
    [InlineData("/internal/employees/10042/vacation-accounts")]
    [InlineData("/internal/employees/10042/vacation-requests?year=2026")]
    public async Task Without_the_role_the_endpoints_are_closed(string path)
    {
        var (api, client, source) = await StartAsync(new FakeSource());
        await using var _ = api;

        using var anonymous = await Get(client, null, path);
        using var otherService = await Get(client, r => r.AsService(BcIntegrationRoles.TimeEntriesRead), path);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        otherService.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        source.Calls.ShouldBe(0);
    }

    [Theory]
    [InlineData("1'0", "/vacation-accounts")]
    [InlineData("10042", "/vacation-requests")]
    [InlineData("10042", "/vacation-requests?year=1999")]
    [InlineData("10042", "/vacation-requests?year=abc")]
    [InlineData("abc def", "/vacation-requests?year=2026")]
    public async Task Invalid_requests_are_refused_without_asking_bc(string number, string suffix)
    {
        var (api, client, source) = await StartAsync(new FakeSource());
        await using var _ = api;

        using var response = await Get(client, Reader, $"/internal/employees/{Uri.EscapeDataString(number)}{suffix}");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        source.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Unknown_personnel_number_is_404()
    {
        var (api, client, _) = await StartAsync(new FakeSource(known: false));
        await using var _ = api;

        using var response = await Get(client, Reader, "/internal/employees/99999/vacation-accounts");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Bc_outage_is_503_without_details()
    {
        var (api, client, _) = await StartAsync(new FakeSource(outage: true));
        await using var _ = api;

        using var response = await Get(client, Reader, "/internal/employees/10042/vacation-accounts");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Http500");
    }
}
