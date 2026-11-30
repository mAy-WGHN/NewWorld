using Portal.Core.OfficeHours;

namespace Portal.Core.Tests;

/// <summary>Slots, presence and time limits of the office hours (decision 54).</summary>
public sealed class OfficeHourSlotsTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly Guid Anna = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Ben = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Privacy = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid Holidays = Guid.Parse("00000000-0000-0000-0000-0000000000c2");

    [Fact]
    public void A_window_is_cut_into_slots_and_a_piece_that_does_not_fit_is_dropped()
    {
        var slots = OfficeHourSlots.Slots(new DateOnly(2026, 12, 8), new TimeOnly(13, 0), new TimeOnly(14, 0), 25, Berlin);

        slots.Select(s => s.Start).ShouldBe([new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 8, 12, 25, 0, TimeSpan.Zero)]); // 13:00 and 13:25 local
        slots.Select(s => s.End - s.Start).ShouldAllBe(d => d == TimeSpan.FromMinutes(25));
        OfficeHourSlots.Slots(new DateOnly(2026, 12, 8), new TimeOnly(13, 0), new TimeOnly(14, 0), 20, Berlin).Count.ShouldBe(3);
    }

    [Fact]
    public void Summer_time_and_the_missing_hour_are_handled()
    {
        OfficeHourSlots.Slots(new DateOnly(2026, 7, 8), new TimeOnly(13, 0), new TimeOnly(13, 30), 30, Berlin).Single().Start.ShouldBe(new DateTimeOffset(2026, 7, 8, 11, 0, 0, TimeSpan.Zero));
        // 28 March 2027: 02:00 to 03:00 does not exist, the slots in it are dropped
        OfficeHourSlots.Slots(new DateOnly(2027, 3, 28), new TimeOnly(1, 30), new TimeOnly(3, 30), 30, Berlin).Select(s => s.Start.UtcDateTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture))
            .ShouldBe(["00:30", "01:00"]); // 01:30 CET, 03:00 CEST; 02:00 and 02:30 are gone
    }

    [Fact]
    public void A_window_that_is_empty_or_has_a_bad_slot_length_gives_no_slot_and_a_problem()
    {
        OfficeHourSlots.Slots(new DateOnly(2026, 12, 8), new TimeOnly(14, 0), new TimeOnly(13, 0), 20, Berlin).ShouldBeEmpty();
        OfficeHourSlots.Slots(new DateOnly(2026, 12, 8), new TimeOnly(13, 0), new TimeOnly(14, 0), 0, Berlin).ShouldBeEmpty();
        OfficeHourSlots.ValidateWindow(new TimeOnly(13, 0), new TimeOnly(14, 0), 20).ShouldBeEmpty();
        OfficeHourSlots.ValidateWindow(new TimeOnly(14, 0), new TimeOnly(13, 0), 20).Single().Field.ShouldBe("endTime");
        OfficeHourSlots.ValidateWindow(new TimeOnly(13, 0), new TimeOnly(14, 0), 4).Single().Field.ShouldBe("slotMinutes");
        OfficeHourSlots.ValidateWindow(new TimeOnly(13, 0), new TimeOnly(13, 10), 20).Single().Field.ShouldBe("slotMinutes"); // shorter than one slot
    }

    [Fact]
    public void Somebody_who_is_away_for_all_topics_or_for_this_topic_is_not_in()
    {
        var date = new DateOnly(2026, 12, 8);
        var away = new List<OfficeHourAway>
        {
            new(Anna, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 11), Privacy), // Anna is away for data protection this week
            new(Ben, new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 8), null), // Ben on the day, for everything
        };

        OfficeHourSlots.Present([Anna, Ben], date, Privacy, away).ShouldBeEmpty();
        OfficeHourSlots.Present([Anna, Ben], date, Holidays, away).ShouldBe([Anna]); // Anna is away only for the other topic
        OfficeHourSlots.Present([Anna, Ben], date.AddDays(1), Privacy, away).ShouldBe([Ben]); // Ben is back
        OfficeHourSlots.Present([Anna, Ben], new DateOnly(2026, 12, 12), Privacy, away).ShouldBe([Anna, Ben]); // the week is over
    }

    [Fact]
    public void Requests_need_a_lead_of_a_day_and_not_more_than_sixty_days_and_cancelling_is_possible_until_a_day_before()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        OfficeHourSlots.CanRequest(now.AddHours(23), now).ShouldBeFalse();
        OfficeHourSlots.CanRequest(now.AddHours(24), now).ShouldBeTrue();
        OfficeHourSlots.CanRequest(now.AddDays(60), now).ShouldBeTrue();
        OfficeHourSlots.CanRequest(now.AddDays(60).AddMinutes(1), now).ShouldBeFalse();
        OfficeHourSlots.CanCancel(now.AddHours(24), now).ShouldBeTrue();
        OfficeHourSlots.CanCancel(now.AddHours(24).AddMinutes(-1), now).ShouldBeFalse();
    }
}
