using System.Net;
using System.Net.Http.Json;
using BcIntegration.Api;
using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;

namespace BcIntegration.Api.Tests;

public sealed class TimeClockEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeClock(Func<BcClockRejection?> answer) : IBcTimeClock
    {
        public List<string> Calls { get; } = [];

        public Task<(BcClockDay? Day, BcClockRejection? Rejection)> GetDayAsync(string personnelNumber, CancellationToken cancellationToken)
        {
            Calls.Add("day " + personnelNumber);
            var refused = answer();
            return Task.FromResult<(BcClockDay?, BcClockRejection?)>(refused is null ? (new BcClockDay(true, false, true, []), null) : (null, refused));
        }

        public Task<BcClockRejection?> StampAsync(string personnelNumber, BcStampDirection direction, CancellationToken cancellationToken)
        {
            Calls.Add(direction + " " + personnelNumber);
            return Task.FromResult(answer());
        }

        public Task<BcClockRejection?> CommentAsync(string personnelNumber, string comment, CancellationToken cancellationToken)
        {
            Calls.Add("comment " + personnelNumber);
            return Task.FromResult(answer());
        }
    }

    private async Task<(BcIntegrationApiFactory Api, HttpClient Client, FakeClock Clock)> StartAsync(Func<BcClockRejection?>? answer = null)
    {
        var clock = new FakeClock(answer ?? (() => null));
        var api = new BcIntegrationApiFactory(await postgres.CreateDatabaseAsync(), s => s.AddScoped<IBcTimeClock>(_ => clock));
        return (api, api.CreateClient(), clock);
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object? body = null, string? role = BcIntegrationRoles.TimeClockUse)
    {
        var request = new HttpRequestMessage(method, "/internal/employees/10042/" + path);
        if (role is not null)
        {
            request.AsService(role);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    [Fact]
    public async Task The_caller_with_the_role_reads_stamps_and_comments()
    {
        var (api, client, clock) = await StartAsync();
        await using var _ = api;

        (await Send(client, HttpMethod.Get, "time-clock")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(client, HttpMethod.Post, "stamps", new { direction = "TravelStart" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Send(client, HttpMethod.Post, "time-comment", new { comment = "Stau" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        clock.Calls.ShouldBe(["day 10042", "TravelStart 10042", "comment 10042"]);
    }

    [Fact]
    public async Task Without_the_role_nothing_is_stamped()
    {
        var (api, client, clock) = await StartAsync();
        await using var _ = api;

        (await Send(client, HttpMethod.Post, "stamps", new { direction = "In" }, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Send(client, HttpMethod.Post, "stamps", new { direction = "In" }, BcIntegrationRoles.TimeEntriesRead)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        clock.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("stamps", "{\"direction\":\"Unknown\"}")]
    [InlineData("stamps", "{\"direction\":\"9\"}")]
    [InlineData("time-comment", "{\"comment\":\" \"}")]
    public async Task Invalid_input_is_refused_without_asking_bc(string path, string json)
    {
        var (api, client, clock) = await StartAsync();
        await using var _ = api;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/employees/10042/" + path) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        request.AsService(BcIntegrationRoles.TimeClockUse);

        (await client.SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        clock.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Refusals_are_409_and_an_outage_is_503()
    {
        var (refusing, client, _) = await StartAsync(() => BcClockRejection.NotPossible);
        await using var a = refusing;
        using var conflict = await Send(client, HttpMethod.Post, "stamps", new { direction = "Out" });
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await conflict.Content.ReadAsStringAsync()).ShouldContain("NotPossible");

        var (broken, other, _) = await StartAsync(() => throw new BcTransientFailureException("Timeout"));
        await using var b = broken;
        (await Send(other, HttpMethod.Post, "stamps", new { direction = "Out" })).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }
}
