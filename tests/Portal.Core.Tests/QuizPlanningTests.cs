using Portal.Core.Quiz;

namespace Portal.Core.Tests;

/// <summary>Assignment and follow-up of the quiz (decision 51).</summary>
public sealed class QuizPlanningTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid P = Guid.Parse("00000000-0000-0000-0000-0000000000f1");
    private static readonly DateOnly Today = new(2026, 11, 27);
    private static readonly QuizPlanSettings Defaults = new(new DateOnly(2026, 11, 1), 12, 14, 14);

    private static QuizPlanPerson Person(DateOnly? entry = null, DateOnly? exit = null, bool open = false, bool any = false, DateOnly? passed = null) =>
        new(P, entry, exit, open, any, passed);

    [Fact]
    public void A_new_person_gets_the_quiz_from_the_entry_date_with_the_deadline_for_new_people()
    {
        var planned = QuizPlanning.Plan(Person(entry: Today), Defaults, Today);

        planned.ShouldBe(new QuizPlanned(P, QuizAssignmentReason.Initial, new DateOnly(2026, 12, 11)));
    }

    [Fact]
    public void A_person_who_entered_earlier_but_was_found_late_is_not_overdue_at_once()
    {
        var planned = QuizPlanning.Plan(Person(entry: new DateOnly(2026, 11, 3)), Defaults, Today);

        planned!.DueOn.ShouldBe(Today.AddDays(14));
    }

    [Fact]
    public void Nobody_is_assigned_automatically_without_a_start_date_and_not_before_it_and_not_before_the_entry()
    {
        QuizPlanning.Plan(Person(entry: Today), Defaults with { AssignFrom = null }, Today).ShouldBeNull();
        QuizPlanning.Plan(Person(entry: new DateOnly(2026, 10, 31)), Defaults, Today).ShouldBeNull(); // entered before the start date: existing staff
        QuizPlanning.Plan(Person(entry: Today.AddDays(1)), Defaults, Today).ShouldBeNull(); // not there yet
        QuizPlanning.Plan(Person(entry: null), Defaults, Today).ShouldBeNull();
    }

    [Fact]
    public void Somebody_with_an_open_assignment_or_who_has_left_gets_nothing()
    {
        QuizPlanning.Plan(Person(entry: Today, open: true), Defaults, Today).ShouldBeNull();
        QuizPlanning.Plan(Person(entry: new DateOnly(2026, 11, 2), exit: Today), Defaults, Today).ShouldBeNull();
        QuizPlanning.Plan(Person(entry: new DateOnly(2026, 11, 2), any: true), Defaults, Today).ShouldBeNull(); // had it already
    }

    [Theory]
    [InlineData("2025-11-27", true)] // exactly twelve months
    [InlineData("2025-11-28", false)]
    [InlineData("2024-02-29", true)]
    public void The_refresh_comes_the_set_number_of_months_after_the_last_passed_quiz(string passed, bool due)
    {
        var planned = QuizPlanning.Plan(Person(entry: new DateOnly(2024, 1, 1), any: true, passed: DateOnly.Parse(passed, System.Globalization.CultureInfo.InvariantCulture)), Defaults, Today);

        (planned is not null).ShouldBe(due);
        if (planned is not null)
        {
            planned.Reason.ShouldBe(QuizAssignmentReason.Refresh);
            planned.DueOn.ShouldBe(Today.AddDays(14));
        }
    }

    [Fact]
    public void Without_a_refresh_interval_there_is_no_refresh() =>
        QuizPlanning.Plan(Person(any: true, passed: new DateOnly(2020, 1, 1)), Defaults with { RefreshMonths = 0 }, Today).ShouldBeNull();

    [Fact]
    public void The_refresh_at_a_leap_day_keeps_the_end_of_the_month() =>
        QuizPlanning.Plan(Person(any: true, passed: new DateOnly(2024, 2, 29)), Defaults with { RefreshMonths = 12 }, new DateOnly(2025, 2, 28))!.Reason.ShouldBe(QuizAssignmentReason.Refresh);

    // ------------------------------------------------------------------ follow-up

    [Fact]
    public void Nothing_failed_is_passed_one_failed_repeats_that_segment_two_repeat_everything()
    {
        QuizFollowUp.Decide([(A, QuizOutcome.Passed), (B, QuizOutcome.Passed)]).Kind.ShouldBe(QuizFollowUpKind.Passed);

        var one = QuizFollowUp.Decide([(A, QuizOutcome.Passed), (B, QuizOutcome.Failed)]);
        one.Kind.ShouldBe(QuizFollowUpKind.RepeatSegments);
        one.SegmentIds.ShouldBe([B]);

        QuizFollowUp.Decide([(A, QuizOutcome.Failed), (B, QuizOutcome.Failed), (C, QuizOutcome.Passed)]).Kind.ShouldBe(QuizFollowUpKind.RepeatAll);
    }

    [Fact]
    public void An_open_segment_keeps_the_result_open_unless_two_have_failed_for_sure()
    {
        QuizFollowUp.Decide([(A, QuizOutcome.Open), (B, QuizOutcome.Passed)]).Kind.ShouldBe(QuizFollowUpKind.Undecided);
        QuizFollowUp.Decide([(A, QuizOutcome.Open), (B, QuizOutcome.Failed)]).Kind.ShouldBe(QuizFollowUpKind.Undecided); // could become two
        QuizFollowUp.Decide([(A, QuizOutcome.Open), (B, QuizOutcome.Failed), (C, QuizOutcome.Failed)]).Kind.ShouldBe(QuizFollowUpKind.RepeatAll);
    }
}
