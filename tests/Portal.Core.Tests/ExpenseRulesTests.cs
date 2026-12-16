using System.Text;
using Portal.Core.Expenses;

namespace Portal.Core.Tests;

/// <summary>The expense statement (decision 68): what an entry must look like, the month of a request, the sums per currency and the PDF.</summary>
public sealed class ExpenseRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 11);
    private static readonly Guid Id = Guid.NewGuid();

    private static List<string> Fields(IReadOnlyList<ExpenseProblem> problems) => [.. problems.Select(p => p.Field)];

    [Fact]
    public void A_complete_entry_is_valid_and_today_is_allowed()
    {
        ExpenseRules.Validate(Today, Today, "Taxi zum Bahnhof", Id, 23.50m, Id).ShouldBeEmpty();
        ExpenseRules.Validate(new DateOnly(2026, 2, 28), Today, "x", Id, 0.01m, Id).ShouldBeEmpty();
    }

    [Fact]
    public void Every_missing_field_is_named()
    {
        Fields(ExpenseRules.Validate(null, Today, null, null, null, null)).ShouldBe(["date", "description", "categoryId", "amount", "currencyId"]);
        Fields(ExpenseRules.Validate(Today, Today, "   ", Id, 5, Id)).ShouldBe(["description"]);
    }

    [Fact]
    public void The_date_must_not_lie_in_the_future()
    {
        Fields(ExpenseRules.Validate(Today.AddDays(1), Today, "x", Id, 5, Id)).ShouldBe(["date"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000000.01)]
    [InlineData(1.234)]
    public void The_amount_is_positive_limited_and_has_two_decimals_at_most(double amount)
    {
        Fields(ExpenseRules.Validate(Today, Today, "x", Id, (decimal)amount, Id)).ShouldBe(["amount"]);
    }

    [Fact]
    public void The_largest_amount_is_still_valid_and_a_long_description_is_not()
    {
        ExpenseRules.Validate(Today, Today, "x", Id, ExpenseRules.MaxAmount, Id).ShouldBeEmpty();
        ExpenseRules.Validate(Today, Today, new string('a', ExpenseRules.MaxDescriptionLength), Id, 1, Id).ShouldBeEmpty();
        Fields(ExpenseRules.Validate(Today, Today, new string('a', ExpenseRules.MaxDescriptionLength + 1), Id, 1, Id)).ShouldBe(["description"]);
    }

    [Theory]
    [InlineData(null, "2026-12-01")]
    [InlineData("", "2026-12-01")]
    [InlineData("2026-12", "2026-12-01")]
    [InlineData("2026-02", "2026-02-01")]
    [InlineData("2025-12", "2025-12-01")]
    [InlineData("2027-01", null)] // has not begun
    [InlineData("2026-13", null)]
    [InlineData("Dezember", null)]
    public void A_month_is_read_from_year_and_month_and_never_from_the_future(string? text, string? expected)
    {
        ExpenseRules.ParseMonth(text, Today).ShouldBe(expected is null ? null : DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_month_of_a_year_change_and_a_leap_day_are_read_right()
    {
        ExpenseRules.ParseMonth("2026-01", new DateOnly(2026, 1, 1)).ShouldBe(new DateOnly(2026, 1, 1));
        ExpenseRules.ParseMonth("2025-12", new DateOnly(2026, 1, 1)).ShouldBe(new DateOnly(2025, 12, 1));
        ExpenseRules.ParseMonth("2028-02", new DateOnly(2028, 2, 29)).ShouldBe(new DateOnly(2028, 2, 1));
    }

    private static ExpenseLine Line(string currency, decimal amount, string description = "x", int day = 1, string category = "Taxi") =>
        new(Guid.NewGuid(), new DateOnly(2026, 12, day), description, category, amount, currency);

    [Fact]
    public void The_sums_are_added_up_per_currency_in_the_order_of_the_list()
    {
        var totals = ExpenseRules.Totals([Line("USD", 10.10m), Line("EUR", 5), Line("EUR", 0.05m), Line("CHF", 1)], ["EUR", "USD"]);

        totals.Select(t => (t.Currency, t.Total, t.Count)).ShouldBe([("EUR", 5.05m, 2), ("USD", 10.10m, 1), ("CHF", 1m, 1)]);
        ExpenseRules.Totals([], ["EUR"]).ShouldBeEmpty();
    }

    [Fact]
    public void Cents_do_not_get_lost_when_many_small_amounts_are_added()
    {
        var lines = Enumerable.Range(0, 100).Select(_ => Line("EUR", 0.10m));

        ExpenseRules.Totals(lines).Single().Total.ShouldBe(10.00m);
    }

    [Fact]
    public void An_amount_is_shown_in_the_german_format()
    {
        ExpenseRules.FormatAmount(1234.5m, "EUR").ShouldBe("1.234,50 EUR");
        ExpenseRules.FormatAmount(0.05m, "CHF").ShouldBe("0,05 CHF");
    }

    [Fact]
    public void The_statistic_has_one_row_per_person_in_name_order_with_sums_per_currency()
    {
        var anna = Guid.NewGuid();
        var ben = Guid.NewGuid();
        var rows = ExpenseRules.PerPerson(
            [(ben, "Ben Bezirk", "200", Line("EUR", 5)), (anna, "Anna Springer", "100", Line("EUR", 10)), (anna, "Anna Springer", "100", Line("USD", 3)), (anna, "Anna Springer", "100", Line("EUR", 2.5m))],
            ["EUR", "USD"]);

        rows.Select(r => (r.Name, r.PersonnelNumber, r.Count)).ShouldBe([("Anna Springer", "100", 3), ("Ben Bezirk", "200", 1)]);
        rows[0].Totals.Select(t => (t.Currency, t.Total)).ShouldBe([("EUR", 12.5m), ("USD", 3m)]);
        ExpenseRules.PerPerson([], ["EUR"]).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("4711", "4711")]
    [InlineData("  KST-4711  ", "KST-4711")]
    [InlineData("1234567890", "1234567890")]
    public void A_cost_center_is_free_text_of_up_to_ten_characters_and_is_trimmed(string input, string expected)
    {
        ExpenseRules.CleanCostCenter(input, out var clean).ShouldBeNull();
        clean.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_cost_center_clears_the_entry(string? input)
    {
        ExpenseRules.CleanCostCenter(input, out var clean).ShouldBeNull();
        clean.ShouldBeNull();
    }

    [Fact]
    public void A_cost_center_longer_than_ten_characters_is_refused()
    {
        var problem = ExpenseRules.CleanCostCenter("12345678901", out _);

        problem.ShouldNotBeNull();
        problem.Field.ShouldBe("costCenter");
        problem.Message.ShouldContain("10");
    }

    [Fact]
    public void The_report_names_the_cost_center_when_there_is_one()
    {
        var with = Text(ExpenseReport.Build(new DateOnly(2026, 10, 1), "Anna", "100", new DateTimeOffset(2026, 10, 31, 9, 0, 0, TimeSpan.Zero), [], ["EUR"], "KST-4711"));
        var without = Text(ExpenseReport.Build(new DateOnly(2026, 10, 1), "Anna", "100", new DateTimeOffset(2026, 10, 31, 9, 0, 0, TimeSpan.Zero), [], ["EUR"]));

        with.ShouldContain("Kostenstelle: KST-4711");
        without.ShouldNotContain("Kostenstelle");
    }

    private static string Text(byte[] pdf) => Encoding.ASCII.GetString(pdf);

    [Fact]
    public void The_report_names_the_person_the_month_and_the_sum_of_every_currency()
    {
        var pdf = ExpenseReport.Build(new DateOnly(2026, 3, 1), "Anna Springer", "12345", new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero),
            [Line("EUR", 12.5m, "Taxi", 2), Line("EUR", 7.5m, "Bahn", 3, "Fahrtkosten"), Line("USD", 40m, "Hotel", 4, "Übernachtung")], ["EUR", "USD"]);

        var text = Text(pdf);
        text.ShouldStartWith("%PDF-1.4");
        text.ShouldContain("Spesenabrechnung \\226 M\\344rz 2026"); // en dash and ä as WinAnsi octal escapes
        text.ShouldContain("Anna Springer");
        text.ShouldContain("Summe EUR: 20,00 EUR");
        text.ShouldContain("Summe USD: 40,00 USD");
        text.ShouldContain("Ausgaben in EUR");
        text.ShouldContain("Ausgaben in USD");
    }

    [Fact]
    public void A_month_without_entries_gives_a_report_that_says_so()
    {
        var pdf = ExpenseReport.Build(new DateOnly(2026, 12, 1), "Anna Springer", "", DateTimeOffset.UnixEpoch, [], ["EUR"]);

        Text(pdf).ShouldContain("keine Ausgaben erfasst");
    }
}
