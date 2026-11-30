using Portal.Core.OfficeHours;

namespace Portal.Core.Tests;

/// <summary>The repetition of an office hour (decision 54): once, daily, weekly, monthly, with an end, in Berlin time.</summary>
public sealed class OfficeHourDatesTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static string Text(IEnumerable<DateOnly> dates) => string.Join(" ", dates.Select(d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Once_is_one_date_and_only_when_it_is_in_the_asked_range()
    {
        var once = new OfficeHourRecurrence();

        Text(OfficeHourDates.Dates(D(2026, 12, 8), once, D(2026, 12, 1), D(2026, 12, 31))).ShouldBe("2026-12-08");
        OfficeHourDates.Dates(D(2026, 12, 8), once, D(2026, 12, 9), D(2026, 12, 31)).ShouldBeEmpty();
        OfficeHourDates.Dates(D(2026, 12, 8), once, D(2026, 12, 31), D(2026, 12, 1)).ShouldBeEmpty();
    }

    [Fact]
    public void Daily_every_third_day_crosses_the_month_and_the_year()
    {
        var rule = new OfficeHourRecurrence(RecurrenceFrequency.Daily, 3);

        Text(OfficeHourDates.Dates(D(2026, 12, 28), rule, D(2026, 12, 28), D(2027, 1, 8))).ShouldBe("2026-12-28 2026-12-31 2027-01-03 2027-01-06");
    }

    [Fact]
    public void Weekly_every_two_weeks_on_tuesday_and_thursday_counts_from_the_week_of_the_start()
    {
        var rule = new OfficeHourRecurrence(RecurrenceFrequency.Weekly, 2, new HashSet<DayOfWeek> { DayOfWeek.Tuesday, DayOfWeek.Thursday });

        // 2026-12-01 is a Tuesday; the next week with dates is two weeks later
        Text(OfficeHourDates.Dates(D(2026, 12, 1), rule, D(2026, 12, 1), D(2026, 12, 31))).ShouldBe("2026-12-01 2026-12-03 2026-12-15 2026-12-17 2026-12-29 2026-12-31");
    }

    [Fact]
    public void Weekly_without_weekdays_uses_the_weekday_of_the_start_and_does_not_look_back_before_the_start()
    {
        var rule = new OfficeHourRecurrence(RecurrenceFrequency.Weekly, 1, new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Friday });

        Text(OfficeHourDates.Dates(D(2026, 12, 3), rule, D(2026, 12, 1), D(2026, 12, 14))).ShouldBe("2026-12-04 2026-12-07 2026-12-11 2026-12-14"); // the Monday before the start is no date
        Text(OfficeHourDates.Dates(D(2026, 12, 3), new OfficeHourRecurrence(RecurrenceFrequency.Weekly), D(2026, 12, 1), D(2026, 12, 20))).ShouldBe("2026-12-03 2026-12-10 2026-12-17");
    }

    [Fact]
    public void Monthly_on_the_first_skips_months_without_the_day_like_the_thirty_first()
    {
        var first = new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.DayOfMonth, Day: 1);
        var thirtyFirst = new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.DayOfMonth, Day: 31);

        Text(OfficeHourDates.Dates(D(2026, 12, 1), first, D(2026, 12, 1), D(2027, 3, 31))).ShouldBe("2026-12-01 2027-01-01 2027-02-01 2027-03-01");
        Text(OfficeHourDates.Dates(D(2026, 12, 1), thirtyFirst, D(2026, 12, 1), D(2027, 4, 30))).ShouldBe("2026-12-31 2027-01-31 2027-03-31");
    }

    [Fact]
    public void Monthly_on_the_second_monday_and_on_the_last_friday()
    {
        var second = new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.NthWeekday, Nth: 2, Weekday: DayOfWeek.Monday);
        var lastFriday = new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.NthWeekday, Nth: 5, Weekday: DayOfWeek.Friday);

        Text(OfficeHourDates.Dates(D(2026, 12, 1), second, D(2026, 12, 1), D(2027, 2, 28))).ShouldBe("2026-12-14 2027-01-11 2027-02-08");
        Text(OfficeHourDates.Dates(D(2026, 12, 1), lastFriday, D(2026, 12, 1), D(2027, 2, 28))).ShouldBe("2026-12-25 2027-01-29 2027-02-26");
    }

    [Fact]
    public void Monthly_on_the_last_day_knows_february_and_the_leap_day()
    {
        var rule = new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.LastDay);

        Text(OfficeHourDates.Dates(D(2027, 1, 15), rule, D(2027, 1, 1), D(2027, 3, 31))).ShouldBe("2027-01-31 2027-02-28 2027-03-31");
        Text(OfficeHourDates.Dates(D(2028, 2, 1), rule, D(2028, 2, 1), D(2028, 2, 29))).ShouldBe("2028-02-29");
    }

    [Fact]
    public void Every_second_month_and_the_start_date_is_the_first_date()
    {
        var rule = new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 2, Mode: MonthlyMode.DayOfMonth, Day: 10);

        Text(OfficeHourDates.Dates(D(2026, 12, 10), rule, D(2026, 12, 1), D(2027, 6, 30))).ShouldBe("2026-12-10 2027-02-10 2027-04-10 2027-06-10");
        OfficeHourDates.Dates(D(2026, 12, 20), new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.DayOfMonth, Day: 10), D(2026, 12, 1), D(2026, 12, 31)).ShouldBeEmpty(); // the 10th of December is before the start
    }

    [Fact]
    public void An_end_date_and_a_count_stop_the_repetition()
    {
        var until = new OfficeHourRecurrence(RecurrenceFrequency.Weekly, Until: D(2026, 12, 17));
        var count = new OfficeHourRecurrence(RecurrenceFrequency.Weekly, Count: 3);

        Text(OfficeHourDates.Dates(D(2026, 12, 3), until, D(2026, 12, 1), D(2027, 12, 31))).ShouldBe("2026-12-03 2026-12-10 2026-12-17");
        Text(OfficeHourDates.Dates(D(2026, 12, 3), count, D(2026, 12, 1), D(2027, 12, 31))).ShouldBe("2026-12-03 2026-12-10 2026-12-17");
        // the count includes the dates before the range
        Text(OfficeHourDates.Dates(D(2026, 12, 3), count, D(2026, 12, 10), D(2027, 12, 31))).ShouldBe("2026-12-10 2026-12-17");
    }

    [Fact]
    public void Wrong_rules_say_what_is_wrong()
    {
        var start = D(2026, 12, 1);

        OfficeHourDates.Validate(new OfficeHourRecurrence(), start).ShouldBeEmpty();
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Weekly, 2, new HashSet<DayOfWeek> { DayOfWeek.Monday }), start).ShouldBeEmpty();
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Daily, 0), start).Single().Field.ShouldBe("interval");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Weekly, 1, new HashSet<DayOfWeek>()), start).Single().Field.ShouldBe("weekdays");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Monthly), start).Single().Field.ShouldBe("mode");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.DayOfMonth, Day: 32), start).Single().Field.ShouldBe("day");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Monthly, 1, Mode: MonthlyMode.NthWeekday, Nth: 6), start).Single().Field.ShouldBe("nth");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Daily, Until: D(2026, 11, 1)), start).Single().Field.ShouldBe("until");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Daily, Count: 0), start).Single().Field.ShouldBe("count");
        OfficeHourDates.Validate(new OfficeHourRecurrence(RecurrenceFrequency.Daily, Until: D(2027, 1, 1), Count: 3), start).Single().Field.ShouldBe("until");
    }

    [Fact]
    public void A_local_time_becomes_utc_with_summer_and_winter_time()
    {
        OfficeHourDates.ToUtc(D(2026, 12, 8), new TimeOnly(14, 0), Berlin).ShouldBe(new DateTimeOffset(2026, 12, 8, 13, 0, 0, TimeSpan.Zero)); // CET
        OfficeHourDates.ToUtc(D(2026, 7, 8), new TimeOnly(14, 0), Berlin).ShouldBe(new DateTimeOffset(2026, 7, 8, 12, 0, 0, TimeSpan.Zero)); // CEST
    }

    [Fact]
    public void The_hour_that_does_not_exist_gives_nothing_and_the_repeated_hour_the_first_one()
    {
        OfficeHourDates.ToUtc(D(2027, 3, 28), new TimeOnly(2, 30), Berlin).ShouldBeNull(); // clocks go from 02:00 to 03:00
        OfficeHourDates.ToUtc(D(2026, 10, 25), new TimeOnly(2, 30), Berlin).ShouldBe(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero)); // 02:30 CEST, the first of the two
    }
}
