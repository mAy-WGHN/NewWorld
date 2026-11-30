using Portal.Core.News;
using Shouldly;

namespace Portal.Core.Tests;

public sealed class NewsPeriodsTests
{
    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-10-19", "2026-10-19")] // Monday
    [InlineData("2026-10-23", "2026-10-19")] // Friday
    [InlineData("2026-10-25", "2026-10-19")] // Sunday belongs to the week that began on Monday
    [InlineData("2026-10-26", "2026-10-26")] // the next Monday
    [InlineData("2027-01-01", "2026-12-28")] // the week over the change of the year
    [InlineData("2028-03-01", "2028-02-28")] // a leap year February
    public void A_week_begins_on_Monday(string date, string monday) =>
        NewsPeriods.Start(NewsScope.Week, D(date)).ShouldBe(D(monday));

    [Fact]
    public void A_day_is_itself_and_a_month_begins_on_the_first()
    {
        NewsPeriods.Start(NewsScope.Day, new DateOnly(2026, 12, 24)).ShouldBe(new DateOnly(2026, 12, 24));
        NewsPeriods.Start(NewsScope.Month, new DateOnly(2026, 12, 31)).ShouldBe(new DateOnly(2026, 12, 1));
    }

    [Theory]
    [InlineData(NewsScope.Day, "2026-10-23", "2026-10-23")]
    [InlineData(NewsScope.Week, "2026-10-19", "2026-10-25")]
    [InlineData(NewsScope.Week, "2026-12-28", "2027-01-03")]
    [InlineData(NewsScope.Month, "2026-12-01", "2026-12-31")]
    [InlineData(NewsScope.Month, "2028-02-01", "2028-02-29")]
    [InlineData(NewsScope.Month, "2027-02-01", "2027-02-28")]
    public void The_end_is_the_last_day_of_the_period(NewsScope scope, string start, string end) =>
        NewsPeriods.End(scope, D(start)).ShouldBe(D(end));

    [Fact]
    public void A_post_is_shown_from_the_start_of_its_period_and_a_period_is_over_after_its_last_day()
    {
        var today = new DateOnly(2026, 10, 23);

        NewsPeriods.HasBegun(new DateOnly(2026, 10, 23), today).ShouldBeTrue();
        NewsPeriods.HasBegun(new DateOnly(2026, 10, 26), today).ShouldBeFalse(); // next week
        NewsPeriods.IsOver(NewsScope.Week, new DateOnly(2026, 10, 19), today).ShouldBeFalse(); // this week is still running
        NewsPeriods.IsOver(NewsScope.Week, new DateOnly(2026, 10, 12), today).ShouldBeTrue();
        NewsPeriods.IsOver(NewsScope.Day, new DateOnly(2026, 10, 22), today).ShouldBeTrue();
        NewsPeriods.IsOver(NewsScope.Day, today, today).ShouldBeFalse();
        NewsPeriods.IsOver(NewsScope.Month, new DateOnly(2026, 10, 1), today).ShouldBeFalse();
        NewsPeriods.IsOver(NewsScope.Month, new DateOnly(2026, 9, 1), today).ShouldBeTrue();
    }

    [Theory]
    [InlineData("day", NewsScope.Day)]
    [InlineData(" Week ", NewsScope.Week)]
    [InlineData("MONTH", NewsScope.Month)]
    public void The_scope_is_read_from_text(string text, NewsScope scope) => NewsPeriods.Parse(text).ShouldBe(scope);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("year")]
    public void An_unknown_scope_is_not_a_scope(string? text) => NewsPeriods.Parse(text).ShouldBeNull();
}
