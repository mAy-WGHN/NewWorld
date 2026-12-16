using System.Globalization;

namespace Portal.Core.Expenses;

/// <summary>A problem with a field of an expense entry (the field as the form names it and a message for the person).</summary>
public sealed record ExpenseProblem(string Field, string Message);

/// <summary>One entry as the rules and the report see it (category and currency by name).</summary>
public sealed record ExpenseLine(Guid Id, DateOnly Date, string Description, string Category, decimal Amount, string Currency);

/// <summary>One person in the statistic of a month: how many expenses and the sums per currency.</summary>
public sealed record ExpensePersonRow(Guid EmployeeId, string Name, string PersonnelNumber, int Count, IReadOnlyList<CurrencyTotal> Totals);

/// <summary>The sum of one currency.</summary>
public sealed record CurrencyTotal(string Currency, decimal Total, int Count);

/// <summary>
/// Spesenabrechnung (decision 68): people who travel for the company (relief staff, district leaders …) enter every expense with date, description, kind
/// of expense, amount and currency; the month is added up per currency. Kinds and currencies are lists the Head Office maintains. Pure rules, no storage.
/// </summary>
public static class ExpenseRules
{
    public const int MaxDescriptionLength = 500;
    public const int MaxNameLength = 100;
    public const decimal MaxAmount = 1_000_000m;

    /// <summary>The cost center of a person is free text of up to this many characters.</summary>
    public const int MaxCostCenterLength = 10;

    /// <summary>The kinds of lists the Head Office maintains.</summary>
    public const string CategoryKind = "categories";

    public const string CurrencyKind = "currencies";

    /// <summary>What is wrong with an entry; empty when it is fine. The date must not lie in the future (<paramref name="today"/> is the local day).</summary>
    public static IReadOnlyList<ExpenseProblem> Validate(DateOnly? date, DateOnly today, string? description, Guid? categoryId, decimal? amount, Guid? currencyId)
    {
        var problems = new List<ExpenseProblem>();
        if (date is null)
        {
            problems.Add(new("date", "Bitte das Datum der Ausgabe angeben."));
        }
        else if (date.Value > today)
        {
            problems.Add(new("date", "Das Datum darf nicht in der Zukunft liegen."));
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            problems.Add(new("description", "Bitte die Ausgabe beschreiben."));
        }
        else if (description.Trim().Length > MaxDescriptionLength)
        {
            problems.Add(new("description", $"Die Beschreibung darf höchstens {MaxDescriptionLength} Zeichen lang sein."));
        }

        if (categoryId is null)
        {
            problems.Add(new("categoryId", "Bitte die Art der Ausgabe wählen."));
        }

        if (amount is null)
        {
            problems.Add(new("amount", "Bitte den Betrag angeben."));
        }
        else if (amount <= 0)
        {
            problems.Add(new("amount", "Der Betrag muss größer als 0 sein."));
        }
        else if (amount > MaxAmount)
        {
            problems.Add(new("amount", $"Der Betrag darf höchstens {MaxAmount.ToString("N0", CultureInfo.GetCultureInfo("de-DE"))} betragen."));
        }
        else if (decimal.Round(amount.Value, 2) != amount.Value)
        {
            problems.Add(new("amount", "Der Betrag darf höchstens zwei Nachkommastellen haben."));
        }

        if (currencyId is null)
        {
            problems.Add(new("currencyId", "Bitte die Währung der Ausgabe wählen."));
        }

        return problems;
    }

    /// <summary>The first day of the month of a request ("2026-12"); empty means the month of <paramref name="today"/>. <c>null</c> when it is no month or has not begun.</summary>
    public static DateOnly? ParseMonth(string? text, DateOnly today)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        if (string.IsNullOrWhiteSpace(text))
        {
            return current;
        }

        if (!DateOnly.TryParseExact(text.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) || month > current)
        {
            return null;
        }

        return month;
    }

    public static string FormatMonth(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>The sums per currency, in the order the currencies are given in <paramref name="order"/> (then by name); currencies without entries do not appear.</summary>
    public static IReadOnlyList<CurrencyTotal> Totals(IEnumerable<ExpenseLine> lines, IReadOnlyList<string>? order = null)
    {
        var rank = (order ?? []).Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i, StringComparer.OrdinalIgnoreCase);
        return [.. lines.GroupBy(l => l.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CurrencyTotal(g.First().Currency, g.Sum(l => l.Amount), g.Count()))
            .OrderBy(t => rank.GetValueOrDefault(t.Currency, int.MaxValue))
            .ThenBy(t => t.Currency, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The cost center the Head Office keeps for a person (free text, at most ten characters): trimmed; empty means "none" (<paramref name="clean"/> is then null).
    /// Returns the problem when it is too long.
    /// </summary>
    public static ExpenseProblem? CleanCostCenter(string? raw, out string? clean)
    {
        clean = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        if (clean is { Length: > MaxCostCenterLength })
        {
            clean = null;
            return new("costCenter", $"Die Kostenstelle darf höchstens {MaxCostCenterLength} Zeichen lang sein.");
        }

        return null;
    }

    /// <summary>One row per person (by name) with the number of expenses and the sums per currency.</summary>
    public static IReadOnlyList<ExpensePersonRow> PerPerson(IEnumerable<(Guid EmployeeId, string Name, string PersonnelNumber, ExpenseLine Line)> entries, IReadOnlyList<string>? currencyOrder = null) =>
        [.. entries.GroupBy(e => e.EmployeeId)
            .Select(g => new ExpensePersonRow(g.Key, g.First().Name, g.First().PersonnelNumber, g.Count(), Totals(g.Select(e => e.Line), currencyOrder)))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.PersonnelNumber, StringComparer.Ordinal)];

    /// <summary>The amount as shown (German format, two decimals) with the currency name behind it: <c>1.234,50 EUR</c>.</summary>
    public static string FormatAmount(decimal amount, string currency) => amount.ToString("N2", CultureInfo.GetCultureInfo("de-DE")) + " " + currency;
}
