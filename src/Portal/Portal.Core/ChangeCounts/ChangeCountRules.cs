using System.Globalization;

namespace Portal.Core.ChangeCounts;

/// <summary>A problem with a field of a count (the key of the field and a message for the person).</summary>
public sealed record ChangeCountProblem(string Field, string Message);

/// <summary>A value that differs from the count before: the key (<c>"200"</c> ... <c>"1"</c> for the rolls by cent value, <c>"other"</c> for the other cash), the earlier and the new value.</summary>
public sealed record ChangeCountDifference(string Key, decimal Previous, decimal Current);

/// <summary>
/// The daily count of the change money (Wechselgeld-Bestandsabfrage, decision 58): the number of rolls per coin value (2 EUR down to 1 cent) and the
/// other cash (change container) in EUR. All values are required (0 is a value); a count that differs from the one before in any value is a difference.
/// TODO(Fachlogik): the number of coins per roll is not known, so there is no total in EUR.
/// </summary>
public static class ChangeCountRules
{
    /// <summary>The coin values in cents, the order of the form: 2 EUR, 1 EUR, 50, 20, 10, 5, 2, 1 cent.</summary>
    public static readonly IReadOnlyList<int> Denominations = [200, 100, 50, 20, 10, 5, 2, 1];

    public const string OtherKey = "other";
    public const int MaxRolls = 10_000;
    public const decimal MaxOther = 1_000_000m;

    /// <summary>How long a count is kept (days); older counts are deleted.</summary>
    public const int RetentionDays = 365;

    public static string Key(int cents) => cents.ToString(CultureInfo.InvariantCulture);

    /// <summary>The label of a key as shown to people: "2 €", "0,50 €", "0,01 €", "Sonstiges Bargeld".</summary>
    public static string Label(string key) =>
        key == OtherKey
            ? "Sonstiges Bargeld (Wechselgeldbehälter)"
            : (int.Parse(key, CultureInfo.InvariantCulture) / 100m).ToString("0.00", CultureInfo.GetCultureInfo("de-DE")).Replace(",00", string.Empty, StringComparison.Ordinal) + " €";

    /// <summary>
    /// Checks a form: every coin value has a whole number of rolls from 0 to <see cref="MaxRolls"/> and the other cash is 0 or more (at most
    /// <see cref="MaxOther"/>, no more than cents). Keys that are not a coin value are refused.
    /// </summary>
    public static IReadOnlyList<ChangeCountProblem> Validate(IReadOnlyDictionary<string, int?>? rolls, decimal? other)
    {
        var problems = new List<ChangeCountProblem>();
        var known = Denominations.Select(Key).ToHashSet(StringComparer.Ordinal);
        foreach (var unknown in (rolls?.Keys ?? []).Where(k => !known.Contains(k)))
        {
            problems.Add(new($"rolls.{unknown}", "Diesen Münzwert gibt es nicht."));
        }

        foreach (var key in known)
        {
            if (rolls is null || !rolls.TryGetValue(key, out var count) || count is null)
            {
                problems.Add(new($"rolls.{key}", $"Bitte die Anzahl für {Label(key)} angeben (0 ist erlaubt)."));
            }
            else if (count < 0 || count > MaxRolls)
            {
                problems.Add(new($"rolls.{key}", $"Bitte eine Anzahl von 0 bis {MaxRolls} angeben."));
            }
        }

        if (other is null)
        {
            problems.Add(new("otherAmount", "Bitte den Betrag für das sonstige Bargeld angeben (0 ist erlaubt)."));
        }
        else if (other < 0 || other > MaxOther || decimal.Round(other.Value, 2) != other.Value)
        {
            problems.Add(new("otherAmount", "Bitte einen Betrag von 0 bis 1.000.000 € mit höchstens zwei Nachkommastellen angeben."));
        }

        return problems;
    }

    /// <summary>
    /// What differs between two counts (in the order of the form, the other cash last); empty if they are the same. A value missing on one side counts as 0.
    /// </summary>
    public static IReadOnlyList<ChangeCountDifference> Differences(
        IReadOnlyDictionary<string, int> previous, decimal previousOther, IReadOnlyDictionary<string, int> current, decimal currentOther)
    {
        var result = new List<ChangeCountDifference>();
        foreach (var key in Denominations.Select(Key))
        {
            var before = previous.GetValueOrDefault(key);
            var now = current.GetValueOrDefault(key);
            if (before != now)
            {
                result.Add(new(key, before, now));
            }
        }

        if (previousOther != currentOther)
        {
            result.Add(new(OtherKey, previousOther, currentOther));
        }

        return result;
    }

    /// <summary>The local day of a moment in the zone of the portal (the day a count belongs to).</summary>
    public static DateOnly DayOf(DateTimeOffset moment, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
}
