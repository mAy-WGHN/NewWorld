using System.Net;
using System.Net.Http.Json;
using BcIntegration.Api;
using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;

namespace BcIntegration.Api.Tests;

public sealed class TimeEntriesEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeSource(Func<string, DateOnly, DateOnly, IReadOnlyList<BcTimeEntry>?> answer) : IBcTimeEntrySource
    {
        public List<(string Number, DateOnly From, DateOnly To)> Calls { get; } = [];

        public Task<IReadOnlyList<BcTimeEntry>?> GetTimeEntriesAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls.Add((personnelNumber, from, to));
            return Task.FromResult(answer(personnelNumber, from, to));
        }
    }

    private static readonly BcTimeEntry Entry = new("F017", new DateOnly(2026, 2, 27), new TimeOnly(22, 0), new DateOnly(2026, 2, 28), new TimeOnly(6, 0), 8m, false, false, "Original");

    private async Task<(BcIntegrationApiFactory Api, HttpClient Client, FakeSource Source)> StartAsync(Func<string, DateOnly, DateOnly, IReadOnlyList<BcTimeEntry>?> answer)
    {
        var source = new FakeSource(answer);
        var api = new BcIntegrationApiFactory(await postgres.CreateDatabaseAsync(), s => s.AddScoped<IBcTimeEntrySource>(_ => source));
        return (api, api.CreateClient(), source);
    }

    private static Task<HttpResponseMessage> Get(HttpClient client, Func<HttpRequestMessage, HttpRequestMessage>? identity, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        identity?.Invoke(request);
        return client.SendAsync(request);
    }

    private static Func<HttpRequestMessage, HttpRequestMessage> Reader => r => r.AsService(BcIntegrationRoles.TimeEntriesRead);

    [Fact]
    public async Task Caller_with_the_role_gets_the_stamps_of_the_whole_month()
    {
        var (api, client, source) = await StartAsync((_, _, _) => [Entry]);
        await using var _ = api;

        using var response = await Get(client, Reader, "/internal/employees/10042/time-entries?month=2026-02");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<TimeEntriesResponse>();
        body!.PersonnelNumber.ShouldBe("10042");
        body.Month.ShouldBe("2026-02");
        body.Entries.ShouldBe([Entry]);
        source.Calls.ShouldBe([("10042", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28))]);
    }

    [Fact]
    public async Task Without_the_role_the_endpoint_is_closed()
    {
        var (api, client, source) = await StartAsync((_, _, _) => [Entry]);
        await using var _ = api;

        using var anonymous = await Get(client, null, "/internal/employees/10042/time-entries?month=2026-02");
        using var otherService = await Get(client, r => r.AsService(BcIntegrationRoles.PinVerify), "/internal/employees/10042/time-entries?month=2026-02");

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        otherService.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        source.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("10042", null)]
    [InlineData("10042", "2026-13")]
    [InlineData("10042", "2026-02-01")]
    [InlineData("10042", "Februar")]
    [InlineData("1'0", "2026-02")]
    [InlineData("abc def", "2026-02")]
    public async Task Invalid_requests_are_refused_without_asking_bc(string number, string? month)
    {
        var (api, client, source) = await StartAsync((_, _, _) => [Entry]);
        await using var _ = api;

        using var response = await Get(client, Reader, $"/internal/employees/{Uri.EscapeDataString(number)}/time-entries" + (month is null ? "" : $"?month={month}"));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Unknown_personnel_number_is_404()
    {
        var (api, client, _) = await StartAsync((_, _, _) => null);
        await using var _ = api;

        using var response = await Get(client, Reader, "/internal/employees/99999/time-entries?month=2026-02");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Bc_outage_is_503_without_details()
    {
        var (api, client, _) = await StartAsync((_, _, _) => throw new BcTransientFailureException("Http500"));
        await using var _ = api;

        using var response = await Get(client, Reader, "/internal/employees/10042/time-entries?month=2026-02");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Http500");
    }
}
