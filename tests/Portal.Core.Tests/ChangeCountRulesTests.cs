using Portal.Core.ChangeCounts;

namespace Portal.Core.Tests;

/// <summary>The daily count of the change money (decision 58): what a form needs, what counts as a difference, the day and the labels.</summary>
public sealed class ChangeCountRulesTests
{
    private static Dictionary<string, int?> Full(int rolls = 3) => ChangeCountRules.Denominations.ToDictionary(ChangeCountRules.Key, _ => (int?)rolls);

    private static Dictionary<string, int> Plain(int rolls = 3) => ChangeCountRules.Denominations.ToDictionary(ChangeCountRules.Key, _ => rolls);

    private static List<string> Fields(IReadOnlyList<ChangeCountProblem> problems) => [.. problems.Select(p => p.Field)];

    [Fact]
    public void A_full_form_is_valid_and_zero_is_a_value()
    {
        ChangeCountRules.Validate(Full(), 125.50m).ShouldBeEmpty();
        ChangeCountRules.Validate(Full(0), 0m).ShouldBeEmpty();
        ChangeCountRules.Validate(Full(ChangeCountRules.MaxRolls), ChangeCountRules.MaxOther).ShouldBeEmpty();
    }

    [Fact]
    public void Every_value_is_required()
    {
        var missing = Full();
        missing.Remove("50");
        missing["5"] = null;

        Fields(ChangeCountRules.Validate(missing, 1m)).ShouldBe(["rolls.50", "rolls.5"], ignoreOrder: true);
        Fields(ChangeCountRules.Validate(null, null)).Count.ShouldBe(ChangeCountRules.Denominations.Count + 1);
        Fields(ChangeCountRules.Validate(Full(), null)).ShouldBe(["otherAmount"]);
    }

    [Fact]
    public void Rolls_are_whole_numbers_within_the_limits_and_the_other_cash_has_cents_at_most()
    {
        var wrong = Full();
        wrong["200"] = -1;
        wrong["1"] = ChangeCountRules.MaxRolls + 1;

        Fields(ChangeCountRules.Validate(wrong, 1m)).ShouldBe(["rolls.200", "rolls.1"], ignoreOrder: true);
        Fields(ChangeCountRules.Validate(Full(), -0.01m)).ShouldBe(["otherAmount"]);
        Fields(ChangeCountRules.Validate(Full(), ChangeCountRules.MaxOther + 0.01m)).ShouldBe(["otherAmount"]);
        Fields(ChangeCountRules.Validate(Full(), 1.234m)).ShouldBe(["otherAmount"]);
    }

    [Fact]
    public void A_value_that_is_not_a_coin_is_refused()
    {
        var extra = Full();
        extra["3"] = 1;

        Fields(ChangeCountRules.Validate(extra, 1m)).ShouldBe(["rolls.3"]);
    }

    [Fact]
    public void The_same_count_has_no_difference()
    {
        ChangeCountRules.Differences(Plain(), 40m, Plain(), 40m).ShouldBeEmpty();
    }

    [Fact]
    public void A_difference_names_the_value_and_both_numbers_in_the_order_of_the_form()
    {
        var now = Plain();
        now["20"] = 5;
        now["200"] = 2;

        var differences = ChangeCountRules.Differences(Plain(), 40m, now, 45.5m);

        differences.Select(d => (d.Key, d.Previous, d.Current)).ShouldBe([("200", 3m, 2m), ("20", 3m, 5m), ("other", 40m, 45.5m)]);
    }

    [Fact]
    public void A_value_missing_on_one_side_counts_as_zero()
    {
        var before = Plain();
        before.Remove("1");

        ChangeCountRules.Differences(before, 0m, Plain(0), 0m).Select(d => d.Key).ShouldBe(["200", "100", "50", "20", "10", "5", "2"]);
        ChangeCountRules.Differences(before, 0m, Plain(3), 0m).Single().Key.ShouldBe("1");
    }

    [Theory]
    [InlineData("2026-03-28T22:59:00Z", 2026, 3, 28)] // 23:59 in Berlin (winter time)
    [InlineData("2026-03-28T23:00:00Z", 2026, 3, 29)] // midnight in Berlin
    [InlineData("2026-03-29T22:30:00Z", 2026, 3, 30)] // after the switch to summer time (UTC+2): 00:30
    [InlineData("2026-10-24T22:00:00Z", 2026, 10, 25)] // 00:00 on the day of the switch back
    [InlineData("2026-10-25T23:30:00Z", 2026, 10, 26)] // 00:30 after the switch back (UTC+1)
    [InlineData("2027-02-28T23:00:00Z", 2027, 3, 1)] // 2027 is no leap year
    [InlineData("2028-02-28T23:00:00Z", 2028, 2, 29)] // leap day
    [InlineData("2026-12-31T23:30:00Z", 2027, 1, 1)] // the turn of the year
    public void A_count_belongs_to_the_local_day(string utc, int year, int month, int day)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

        ChangeCountRules.DayOf(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), zone).ShouldBe(new DateOnly(year, month, day));
    }

    [Theory]
    [InlineData("200", "2 €")]
    [InlineData("100", "1 €")]
    [InlineData("50", "0,50 €")]
    [InlineData("5", "0,05 €")]
    [InlineData("1", "0,01 €")]
    public void The_labels_are_the_coin_values(string key, string label) => ChangeCountRules.Label(key).ShouldBe(label);

    [Fact]
    public void The_other_cash_has_its_own_label()
    {
        ChangeCountRules.Label(ChangeCountRules.OtherKey).ShouldContain("Sonstiges Bargeld");
    }
}
