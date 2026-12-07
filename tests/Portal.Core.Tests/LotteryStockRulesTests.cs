using Portal.Core.LotteryStocks;

namespace Portal.Core.Tests;

/// <summary>The daily lottery stock (decision 64): which fields a form has, what is valid and the labels.</summary>
public sealed class LotteryStockRulesTests
{
    private static Dictionary<string, decimal?> Full(int tickets = 5, decimal amount = 12.50m) =>
        LotteryStockRules.Keys.ToDictionary(k => k, k => (decimal?)(LotteryStockRules.IsTickets(k) ? tickets : amount));

    private static List<string> Fields(IReadOnlyList<LotteryStockProblem> problems) => [.. problems.Select(p => p.Field)];

    [Fact]
    public void The_form_has_tickets_and_sales_for_eight_games_and_two_cash_amounts()
    {
        LotteryStockRules.Games.Count.ShouldBe(8);
        LotteryStockRules.Keys.Count.ShouldBe(8 + 8 + 2);
        LotteryStockRules.Keys.Distinct().Count().ShouldBe(LotteryStockRules.Keys.Count);
    }

    [Fact]
    public void A_full_form_is_valid_and_zero_is_a_value()
    {
        LotteryStockRules.Validate(Full()).ShouldBeEmpty();
        LotteryStockRules.Validate(Full(0, 0m)).ShouldBeEmpty();
        LotteryStockRules.Validate(Full(LotteryStockRules.MaxTickets, LotteryStockRules.MaxAmount)).ShouldBeEmpty();
    }

    [Fact]
    public void Every_field_is_required_and_unknown_fields_are_refused()
    {
        var values = Full();
        values.Remove(LotteryStockRules.CashZReportKey);
        values[LotteryStockRules.TicketsKey("bayernlos")] = null;
        values["tickets.unknown"] = 1;

        Fields(LotteryStockRules.Validate(values)).ShouldBe(["values.tickets.unknown", "values.tickets.bayernlos", "values.cash.zreport"], ignoreOrder: true);
        Fields(LotteryStockRules.Validate(null)).Count.ShouldBe(LotteryStockRules.Keys.Count);
    }

    [Fact]
    public void Tickets_are_whole_numbers_and_amounts_have_at_most_two_decimals()
    {
        var values = Full();
        values[LotteryStockRules.TicketsKey("magic7")] = 2.5m;
        values[LotteryStockRules.TicketsKey("diridari")] = -1;
        values[LotteryStockRules.TicketsKey("ruckzuck")] = LotteryStockRules.MaxTickets + 1;
        values[LotteryStockRules.SalesKey("bayernlos")] = 1.234m;
        values[LotteryStockRules.CashLotteryKey] = -0.01m;
        values[LotteryStockRules.CashZReportKey] = LotteryStockRules.MaxAmount + 1;

        Fields(LotteryStockRules.Validate(values)).ShouldBe(
            ["values.tickets.magic7", "values.tickets.diridari", "values.tickets.ruckzuck", "values.sales.bayernlos", "values.cash.lottery", "values.cash.zreport"], ignoreOrder: true);
    }

    [Fact]
    public void Labels_name_the_game_and_the_kind_of_value()
    {
        LotteryStockRules.Label(LotteryStockRules.TicketsKey("bayernlos")).ShouldBe("Bayernlos (Anzahl der Lose)");
        LotteryStockRules.Label(LotteryStockRules.SalesKey("rubbel100")).ShouldBe("Losverkauf Terminal RUBBEL DIE 100 in €");
        LotteryStockRules.Label(LotteryStockRules.CashLotteryKey).ShouldBe("Kassenbestand Lotto aus Lottokasse");
        LotteryStockRules.Label(LotteryStockRules.CashZReportKey).ShouldBe("Kassenbestand Lotto Z-Bericht");
    }
}
