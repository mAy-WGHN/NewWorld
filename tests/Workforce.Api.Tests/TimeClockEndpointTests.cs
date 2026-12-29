using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;
using Workforce.Api;
using Workforce.Core.TimeEntries;
using Workforce.Infrastructure;
using static Workforce.Api.Tests.WorkforceApi;

namespace Workforce.Api.Tests;

/// <summary>The time clock is for the signed-in person only; the personnel number never comes from the request.</summary>
public sealed class TimeClockEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class FakeClock(Func<ClockResult> answer) : ITimeClockGateway
    {
        public List<string> Calls { get; } = [];

        public Task<ClockResult> GetDayAsync(string personnelNumber, CancellationToken cancellationToken) => Call("day " + personnelNumber);

        public Task<ClockResult> StampAsync(string personnelNumber, StampDirection direction, CancellationToken cancellationToken) => Call(direction + " " + personnelNumber);

        public Task<ClockResult> CommentAsync(string personnelNumber, string comment, CancellationToken cancellationToken) => Call(comment + " " + personnelNumber);

        public Task<PayMonthResult> GetPayMonthAsync(string personnelNumber, string month, CancellationToken cancellationToken)
        {
            Calls.Add(month + " " + personnelNumber);
            return Task.FromResult<PayMonthResult>(new PayMonthResult.Found(new PayMonth(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
                [new PayDay(new DateOnly(2026, 12, 1), 7.5m, 1m, 0.5m, 0m, null, false, false, null)])));
        }

        private Task<ClockResult> Call(string what)
        {
            Calls.Add(what);
            return Task.FromResult(answer());
        }
    }

    private async Task<(WorkforceApi Api, FakeClock Clock)> StartAsync(Func<ClockResult>? answer = null)
    {
        var clock = new FakeClock(answer ?? (() => new ClockResult.Ok()));
        var api = await WorkforceApi.StartAsync(postgres, s => s.AddScoped<ITimeClockGateway>(_ => clock));
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkforceDbContext>();
        (await db.People.FindAsync(Erika))!.PersonnelNumber = "1001";
        await db.SaveChangesAsync();
        api.Grant(Erika, new TestGrant(TimeEntryPrivileges.StampOwn));
        api.Grant(Ben, new TestGrant(TimeEntryPrivileges.StampOwn));
        return (api, clock);
    }

    [Fact]
    public async Task The_person_stamps_and_asks_the_state_under_their_own_number()
    {
        var (api, clock) = await StartAsync();
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Erika, new StampBody("In"))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/comment", Erika, new CommentBody("  Stau  "))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        clock.Calls.ShouldBe(["In 1001", "Stau 1001"]);
    }

    [Fact]
    public async Task The_own_paid_month_needs_the_read_privilege()
    {
        var (api, clock) = await StartAsync();
        await using var _ = api;
        api.Grant(Erika, new TestGrant(TimeEntryPrivileges.ReadOwn));

        var month = await api.GetAsync<PayMonth>("/api/me/time-month?month=2026-12", Erika);

        month.Days.Single().Work.ShouldBe(7.5m);
        clock.Calls.ShouldBe(["2026-12 1001"]);
        (await api.SendAsync(HttpMethod.Get, "/api/me/time-month?month=2026-13", Erika)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await api.SendAsync(HttpMethod.Get, "/api/me/time-month?month=2026-12", Guid.CreateVersion7())).StatusCode.ShouldBe(HttpStatusCode.Forbidden); // nobody has rights
    }

    [Fact]
    public async Task The_state_of_the_day_is_returned()
    {
        var day = new ClockDay(true, false, true, [new ClockEntry("08:00", null, "Augsburg", false, true)]);
        var (api, _) = await StartAsync(() => new ClockResult.Ok(day));
        await using var a = api;

        var view = await api.GetAsync<ClockDay>("/api/me/time-clock", Erika);

        view.ClockedIn.ShouldBeTrue();
        view.Entries.ShouldBe(day.Entries);
    }

    [Fact]
    public async Task A_break_started_here_is_shown_as_a_break_until_the_next_stamp()
    {
        // The fixed clock is 12:00 UTC, 14:00 in Germany: BC closed the stamp at that time.
        var day = new ClockDay(false, false, true, [new ClockEntry("08:00", "14:00", "Augsburg", false, false)]);
        var (api, _) = await StartAsync(() => new ClockResult.Ok(day));
        await using var a = api;

        (await api.GetAsync<ClockDay>("/api/me/time-clock", Erika)).OnBreak.ShouldBeFalse();

        await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Erika, new StampBody("PauseStart"));
        (await api.GetAsync<ClockDay>("/api/me/time-clock", Erika)).OnBreak.ShouldBeTrue();

        await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Erika, new StampBody("Out"));
        (await api.GetAsync<ClockDay>("/api/me/time-clock", Erika)).OnBreak.ShouldBeFalse();
    }

    [Theory]
    [InlineData("2026-03-29 12:01", "12:00", false, "2026-03-29 13:00", true)] // day of the change to summer time
    [InlineData("2026-03-29 12:00", "11:00", false, "2026-03-29 13:00", false)] // BC ended the last stamp at another time
    [InlineData("2026-03-29 12:00", "12:00", true, "2026-03-29 13:00", false)] // working again
    [InlineData("2028-02-28 23:59", "23:59", false, "2028-02-29 00:05", false)] // a break does not last over midnight
    public void The_memory_of_a_break_counts_only_while_bc_agrees(string started, string lastExit, bool clockedIn, string now, bool expected)
    {
        var day = new ClockDay(clockedIn, false, true, [new ClockEntry("08:00", lastExit, "Augsburg", false, false)]);
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        ClockPause.IsOnBreak(day, DateTime.Parse(started, culture), DateTime.Parse(now, culture)).ShouldBe(expected);
    }

    [Fact]
    public async Task Without_the_privilege_or_sign_in_nothing_happens()
    {
        var (api, clock) = await StartAsync();
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Max, new StampBody("In"))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, "/api/me/time-clock", Max)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", null, new StampBody("In"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        clock.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("Break")]
    [InlineData(null)]
    public async Task An_unknown_direction_is_422(string? direction)
    {
        var (api, clock) = await StartAsync();
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Erika, new StampBody(direction))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/comment", Erika, new CommentBody(new string('a', 251)))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        clock.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Refusals_outages_and_people_without_a_number_are_told_apart()
    {
        var (api, clock) = await StartAsync(() => new ClockResult.Refused("NotPossible"));
        await using var _ = api;

        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Erika, new StampBody("Out"))).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await api.SendAsync(HttpMethod.Post, "/api/me/time-clock/stamps", Ben, new StampBody("Out"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        clock.Calls.ShouldBe(["Out 1001"]);

        var (down, _) = await StartAsync(() => new ClockResult.Unavailable());
        await using var b = down;
        (await down.SendAsync(HttpMethod.Get, "/api/me/time-clock", Erika)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }
}
