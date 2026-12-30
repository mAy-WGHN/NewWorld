using Access.Core.Login;
using Microsoft.Extensions.Time.Testing;

namespace Access.Core.Tests;

public class LoginThrottleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero));

    private static bool Fail(LoginThrottle throttle, string key) => throttle.TryAcquire(key, 3, out _) is not null;

    private LoginThrottle Throttle() => new(_time, new LoginThrottleOptions { MaxFailures = 3, Window = TimeSpan.FromMinutes(15) });

    [Fact]
    public void Locks_after_the_maximum_number_of_failures_and_reports_when_it_ends()
    {
        var throttle = Throttle();
        for (var i = 0; i < 3; i++)
        {
            Fail(throttle, "10042").ShouldBeTrue();
        }

        throttle.TryAcquire("10042", 3, out var until).ShouldBeNull();
        until.ShouldBe(_time.GetUtcNow().AddMinutes(15));
    }

    [Fact]
    public void Lock_ends_when_the_failures_leave_the_window()
    {
        var throttle = Throttle();
        for (var i = 0; i < 3; i++)
        {
            Fail(throttle, "10042");
        }

        _time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1)); // crosses the change to winter time on this night

        Fail(throttle, "10042").ShouldBeTrue();
    }

    [Fact]
    public void Success_resets_the_failures_of_that_key_only()
    {
        var throttle = Throttle();
        Fail(throttle, "10042");
        Fail(throttle, "10042");
        Fail(throttle, "10043");

        throttle.RecordSuccess("10042");
        Fail(throttle, "10042");

        throttle.Failures("10042").ShouldBe(1);
        throttle.Failures("10043").ShouldBe(1);
    }

    [Fact]
    public void Keys_are_independent() 
    {
        var throttle = Throttle();
        for (var i = 0; i < 3; i++)
        {
            Fail(throttle, "10042");
        }

        Fail(throttle, "10043").ShouldBeTrue();
    }

    [Fact]
    public void A_released_attempt_does_not_count()
    {
        var throttle = Throttle();
        var attempt = throttle.TryAcquire("10042", 3, out _).ShouldNotBeNull();

        throttle.Release("10042", attempt);

        throttle.Failures("10042").ShouldBe(0);
        throttle.TrackedKeys.ShouldBe(0);
    }

    [Fact]
    public void Keys_nobody_asks_about_again_are_dropped_after_the_window()
    {
        var throttle = Throttle();
        for (var i = 0; i < 50; i++)
        {
            Fail(throttle, "guess-" + i);
        }

        _time.Advance(TimeSpan.FromMinutes(15));
        Fail(throttle, "10042");

        throttle.TrackedKeys.ShouldBe(1);
    }
}
