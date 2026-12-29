using Portal.Core.StoreChecks;

namespace Portal.Core.Tests;

public sealed class StoreCheckStatisticsTests
{
    [Theory]
    [InlineData("2026-12-28", "2025-12-29")]
    [InlineData("2028-02-29", "2027-03-01")]
    [InlineData("2027-01-01", "2026-01-02")]
    public void Without_dates_the_range_is_the_last_year(string today, string from)
    {
        var (since, until) = StoreCheckStatistics.Range(null, null, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        since.ShouldBe(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture));
        until.ShouldBe(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Given_dates_are_kept()
    {
        var day = new DateOnly(2026, 3, 29);
        StoreCheckStatistics.Range(day, day, new DateOnly(2026, 12, 28)).ShouldBe((day, day));
    }

    [Fact]
    public void Fulfilment_counts_only_rated_points_that_apply()
    {
        StoreCheckStatistics.Percent(ok: 2, warn: 1, bad: 0).ShouldBe(67);
        StoreCheckStatistics.Percent(ok: 0, warn: 0, bad: 0).ShouldBeNull();
    }

    [Fact]
    public void Months_stores_sections_and_points_are_summed_up()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var facts = new[]
        {
            new StoreCheckFact(a, new DateOnly(2026, 11, 30), new Dictionary<string, string> { ["exterior.1"] = "bad", ["exterior.2"] = "ok" }),
            new StoreCheckFact(a, new DateOnly(2026, 12, 1), new Dictionary<string, string> { ["exterior.1"] = "ok", ["team.1"] = "warn", ["team.2"] = "na", ["gone.1"] = "bad" }),
        };

        var result = StoreCheckStatistics.Summarise(facts, [a, b], StoreCheckCatalog.Sections);

        result.Total.ShouldBe(new StoreCheckCounts(Ok: 2, Warn: 1, Bad: 1));
        result.Months.Select(m => (m.Month, m.Checks)).ShouldBe([("2026-11", 1), ("2026-12", 1)]);
        var first = result.Stores.Single(s => s.StoreId == a);
        (first.Checks, first.LastVisit).ShouldBe((2, new DateOnly(2026, 12, 1)));
        first.Last.ShouldBe(new StoreCheckCounts(1, 1, 0));
        result.Stores.Single(s => s.StoreId == b).Checks.ShouldBe(0);
        result.Sections.Select(s => s.Key).ShouldBe(["exterior", "team"]);
        result.Points[0].Key.ShouldBe("exterior.1");
        result.Points[0].Counts.ShouldBe(new StoreCheckCounts(1, 0, 1));
        result.Points.ShouldNotContain(p => p.Key == "gone.1");
        // every "Handlungsbedarf" with its store and visit, newest first
        result.Findings.Select(f => (f.StoreId, f.VisitDate, f.Key, f.Section)).ShouldBe([(a, new DateOnly(2026, 11, 30), "exterior.1", "Außenwirkung & erster Eindruck")]);
    }
}
