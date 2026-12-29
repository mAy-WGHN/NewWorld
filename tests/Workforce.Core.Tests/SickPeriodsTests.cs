using Shouldly;
using Workforce.Core.Absences;

namespace Workforce.Core.Tests;

public sealed class SickPeriodsTests
{
    private static SickPeriod P(string from, string? to) => new(DateOnly.Parse(from, null), to is null ? null : DateOnly.Parse(to, null));

    [Fact]
    public void Follow_up_notes_without_a_gap_become_one_period() =>
        SickPeriods.Merge([P("2026-11-05", "2026-11-09"), P("2026-11-01", "2026-11-04")]).ShouldBe([P("2026-11-01", "2026-11-09")]);

    [Fact]
    public void A_day_between_two_notes_keeps_them_apart() =>
        SickPeriods.Merge([P("2026-11-01", "2026-11-04"), P("2026-11-06", "2026-11-09")]).ShouldBe([P("2026-11-01", "2026-11-04"), P("2026-11-06", "2026-11-09")]);

    [Theory]
    [InlineData("2026-12-31", "2027-01-01")]
    [InlineData("2028-02-28", "2028-02-29")]
    [InlineData("2028-02-29", "2028-03-01")]
    [InlineData("2026-10-31", "2026-11-01")]
    public void Adjacent_days_across_month_year_and_leap_day_are_merged(string lastDay, string nextDay) =>
        SickPeriods.Merge([P(lastDay, lastDay), P(nextDay, nextDay)]).ShouldBe([P(lastDay, nextDay)]);

    [Fact]
    public void An_overlapping_or_contained_note_does_not_shorten_the_period() =>
        SickPeriods.Merge([P("2026-11-01", "2026-11-10"), P("2026-11-03", "2026-11-04")]).ShouldBe([P("2026-11-01", "2026-11-10")]);

    [Fact]
    public void A_note_without_a_last_day_stays_open() =>
        SickPeriods.Merge([P("2026-11-01", null), P("2026-11-20", "2026-11-22")]).ShouldBe([P("2026-11-01", null)]);
}
