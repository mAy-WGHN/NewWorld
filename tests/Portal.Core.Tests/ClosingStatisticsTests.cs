using Portal.Core.Closing;

namespace Portal.Core.Tests;

public sealed class ClosingStatisticsTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 7);

    [Fact]
    public void The_range_never_ends_after_today_never_exceeds_the_maximum_and_defaults_to_thirty_days()
    {
        ClosingStatistics.Range(null, null, Today).ShouldBe((Today.AddDays(-29), Today));
        ClosingStatistics.Range(null, Today.AddDays(5), Today).Until.ShouldBe(Today);
        ClosingStatistics.Range(new DateOnly(2026, 1, 1), null, Today).Since.ShouldBe(Today.AddDays(-91));
        ClosingStatistics.Range(Today.AddDays(3), Today, Today).ShouldBe((Today, Today));
    }

    [Fact]
    public void A_day_counts_completed_started_and_missed_stores_and_today_has_stores_that_did_not_start_yet()
    {
        var runs = new[]
        {
            new ClosingRunFact(A, Today.AddDays(-1), true), new ClosingRunFact(B, Today.AddDays(-1), false), // C did nothing
            new ClosingRunFact(A, Today, true),
        };

        var days = ClosingStatistics.PerDay([A, B, C], runs, Today.AddDays(-1), Today, Today);

        days[0].ShouldBe(new ClosingDayStat(Today.AddDays(-1), 3, 1, 1, 1, 0));
        days[1].ShouldBe(new ClosingDayStat(Today, 3, 1, 0, 0, 2));
    }

    [Fact]
    public void Runs_of_stores_that_do_not_have_to_close_are_not_counted_and_two_runs_of_a_store_on_one_day_count_once()
    {
        var runs = new[] { new ClosingRunFact(C, Today, true), new ClosingRunFact(A, Today, false), new ClosingRunFact(A, Today, true) };

        var day = ClosingStatistics.PerDay([A, B], runs, Today, Today, Today).Single();

        day.ShouldBe(new ClosingDayStat(Today, 2, 1, 0, 0, 1));
    }

    [Fact]
    public void A_store_is_evaluated_for_the_days_that_are_over_and_for_today_only_once_it_started()
    {
        var since = Today.AddDays(-3);
        var runs = new[] { new ClosingRunFact(A, Today.AddDays(-3), true), new ClosingRunFact(A, Today.AddDays(-2), false), new ClosingRunFact(B, Today, false) };

        var stats = ClosingStatistics.PerStore([A, B, C], runs, since, Today, Today).ToDictionary(s => s.StoreId);

        stats[A].ShouldBe(new ClosingStoreStat(A, 3, 1, 1, 1, "none")); // done, half, missed; today not started: not counted yet
        stats[B].ShouldBe(new ClosingStoreStat(B, 4, 0, 1, 3, "open"));
        stats[C].ShouldBe(new ClosingStoreStat(C, 3, 0, 0, 3, "none"));
    }

    [Fact]
    public void A_range_that_does_not_reach_today_has_no_state_for_today()
    {
        ClosingStatistics.PerStore([A], [], Today.AddDays(-5), Today.AddDays(-2), Today).Single().TodayState.ShouldBe(string.Empty);
        ClosingStatistics.PerStore([A], [new ClosingRunFact(A, Today, true)], Today, Today, Today).Single().TodayState.ShouldBe("done");
    }
}
