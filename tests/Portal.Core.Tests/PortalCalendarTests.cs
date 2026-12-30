using Microsoft.Extensions.Time.Testing;
using Portal.Core;
using Portal.Core.Logbook;

namespace Portal.Core.Tests;

/// <summary>The Portal's day and time follow the zone of the stores, not the zone of the server.</summary>
public sealed class PortalCalendarTests
{
    [Theory]
    [InlineData("2026-10-23T21:59:00Z", "2026-10-23")] // summer time: two hours ahead
    [InlineData("2026-10-23T22:00:00Z", "2026-10-24")]
    [InlineData("2026-10-25T23:00:00Z", "2026-10-26")] // after the clocks went back: one hour ahead
    [InlineData("2026-12-31T23:30:00Z", "2027-01-01")]
    [InlineData("2028-02-28T23:00:00Z", "2028-02-29")]
    public void Today_is_the_day_in_the_stores_even_on_a_server_in_utc(string now, string today)
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)); // its local zone is UTC
        var calendar = new PortalCalendar(time, new LogbookOptions());

        calendar.Today.ShouldBe(DateOnly.ParseExact(today, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        calendar.Now.UtcDateTime.ShouldBe(time.GetUtcNow().UtcDateTime);
        DateOnly.FromDateTime(calendar.Now.DateTime).ShouldBe(calendar.Today);
    }
}
