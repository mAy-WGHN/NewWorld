using System.Globalization;

namespace Portal.Core.LotteryStocks;

/// <summary>A problem with a field of a count (the key of the field and a message for the person).</summary>
public sealed record LotteryStockProblem(string Field, string Message);

/// <summary>A game of the form: the key (part of the field keys) and the name as shown.</summary>
public sealed record LotteryGame(string Key, string Name);

/// <summary>
/// The daily lottery stock of a store (Losbestand, decision 64): per game the number of tickets and the sales of the terminal in EUR, plus the cash of the
/// lottery till and of the Z report. Same mechanics as the change money count (decision 58): once a day, blind, correction possible, all values required
/// (0 is a value). Values are kept as a flat map by field key: <c>tickets.{game}</c> (whole number), <c>sales.{game}</c> (EUR), <c>cash.lottery</c>, <c>cash.zreport</c>.
/// TODO(Fachlogik): no comparison with the day before and no alerts (the stock changes with every sale); what counts as a difference is open.
/// </summary>
public static class LotteryStockRules
{
    /// <summary>The games in the order of the form.</summary>
    public static readonly IReadOnlyList<LotteryGame> Games =
    [
        new("bayernlos", "Bayernlos"),
        new("extragehalt", "EXTRA GEHALT"),
        new("bayerngluck", "BayernGLÜCK"),
        new("ruckzuck", "RUCK ZUCK"),
        new("diridari", "diridari"),
        new("magic7", "MAGIC 7"),
        new("megagehalt", "MEGA GEHALT"),
        new("rubbel100", "RUBBEL DIE 100"),
    ];

    public const string CashLotteryKey = "cash.lottery";
    public const string CashZReportKey = "cash.zreport";

    public const int MaxTickets = 100_000;
    public const decimal MaxAmount = 1_000_000m;

    /// <summary>How long a count is kept (days); older counts are deleted.</summary>
    public const int RetentionDays = 365;

    public static string TicketsKey(string game) => "tickets." + game;

    public static string SalesKey(string game) => "sales." + game;

    /// <summary>All field keys of the form in order: tickets per game, sales per game, the two cash amounts.</summary>
    public static IReadOnlyList<string> Keys { get; } =
    [
        .. Games.Select(g => TicketsKey(g.Key)),
        .. Games.Select(g => SalesKey(g.Key)),
        CashLotteryKey,
        CashZReportKey,
    ];

    public static bool IsTickets(string key) => key.StartsWith("tickets.", StringComparison.Ordinal);

    /// <summary>The label of a field as shown to people.</summary>
    public static string Label(string key)
    {
        var name = Games.FirstOrDefault(g => key == TicketsKey(g.Key) || key == SalesKey(g.Key))?.Name;
        return key switch
        {
            CashLotteryKey => "Kassenbestand Lotto aus Lottokasse",
            CashZReportKey => "Kassenbestand Lotto Z-Bericht",
            _ when IsTickets(key) && name is not null => $"{name} (Anzahl der Lose)",
            _ when name is not null => $"Losverkauf Terminal {name} in €",
            _ => key,
        };
    }

    /// <summary>
    /// Checks a form: every field is present; ticket counts are whole numbers from 0 to <see cref="MaxTickets"/>, amounts 0 to <see cref="MaxAmount"/> with at most
    /// two decimals. Keys that are not part of the form are refused.
    /// </summary>
    public static IReadOnlyList<LotteryStockProblem> Validate(IReadOnlyDictionary<string, decimal?>? values)
    {
        var problems = new List<LotteryStockProblem>();
        var known = Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var unknown in (values?.Keys ?? []).Where(k => !known.Contains(k)))
        {
            problems.Add(new($"values.{unknown}", "Dieses Feld gibt es nicht."));
        }

        foreach (var key in Keys)
        {
            if (values is null || !values.TryGetValue(key, out var value) || value is null)
            {
                problems.Add(new($"values.{key}", $"Bitte „{Label(key)}“ angeben (0 ist erlaubt)."));
            }
            else if (IsTickets(key))
            {
                if (value < 0 || value > MaxTickets || decimal.Truncate(value.Value) != value)
                {
                    problems.Add(new($"values.{key}", $"Bitte „{Label(key)}“ als ganze Zahl von 0 bis {MaxTickets.ToString("N0", CultureInfo.GetCultureInfo("de-DE"))} angeben."));
                }
            }
            else if (value < 0 || value > MaxAmount || decimal.Round(value.Value, 2) != value)
            {
                problems.Add(new($"values.{key}", $"Bitte „{Label(key)}“ als Betrag von 0 bis 1.000.000 € mit höchstens zwei Nachkommastellen angeben."));
            }
        }

        return problems;
    }
}
