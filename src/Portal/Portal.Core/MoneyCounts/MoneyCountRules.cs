using System.Globalization;

namespace Portal.Core.MoneyCounts;

/// <summary>A problem with a field of a count (the key of the field and a message for the person).</summary>
public sealed record MoneyCountProblem(string Field, string Message);

/// <summary>A banknote of the form: the key (part of the field keys), the value in EUR and the name as shown.</summary>
public sealed record Banknote(string Key, int Value, string Name);

/// <summary>
/// The daily money count of a store (Geldzählung, decision 65): per euro banknote the <b>number of notes</b> (no coins, no amounts: 15 times the 5 € note is
/// entered as 15). Same mechanics as the change money count (decision 58) and the lottery stock (decision 64): once a day, blind, a second count on the same day is a
/// correction, all values required (0 is a value). Values are kept as a flat map by field key <c>notes.{value}</c> (whole numbers); the total is calculated.
/// TODO(Fachlogik): no comparison with the day before and no alerts; what counts as a difference (or a target amount) is open.
/// </summary>
public static class MoneyCountRules
{
    /// <summary>All euro banknotes in the order of the form.</summary>
    public static readonly IReadOnlyList<Banknote> Notes =
    [
        new("5", 5, "5 €"),
        new("10", 10, "10 €"),
        new("20", 20, "20 €"),
        new("50", 50, "50 €"),
        new("100", 100, "100 €"),
        new("200", 200, "200 €"),
        new("500", 500, "500 €"),
    ];

    public const int MaxNotes = 100_000;

    /// <summary>How long a count is kept (days); older counts are deleted.</summary>
    public const int RetentionDays = 365;

    public static string NotesKey(string note) => "notes." + note;

    /// <summary>All field keys of the form in order.</summary>
    public static IReadOnlyList<string> Keys { get; } = [.. Notes.Select(n => NotesKey(n.Key))];

    /// <summary>The label of a field as shown to people.</summary>
    public static string Label(string key)
    {
        var note = Notes.FirstOrDefault(n => key == NotesKey(n.Key));
        return note is null ? key : $"{note.Name}-Scheine (Anzahl)";
    }

    /// <summary>The total in EUR of a count (unknown keys are ignored).</summary>
    public static decimal Total(IReadOnlyDictionary<string, decimal> values) =>
        Notes.Sum(n => values.TryGetValue(NotesKey(n.Key), out var count) ? count * n.Value : 0m);

    /// <summary>Checks a form: every field is present and a whole number from 0 to <see cref="MaxNotes"/>. Keys that are not part of the form are refused.</summary>
    public static IReadOnlyList<MoneyCountProblem> Validate(IReadOnlyDictionary<string, decimal?>? values)
    {
        var problems = new List<MoneyCountProblem>();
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
            else if (value < 0 || value > MaxNotes || decimal.Truncate(value.Value) != value)
            {
                problems.Add(new($"values.{key}", $"Bitte „{Label(key)}“ als ganze Zahl von 0 bis {MaxNotes.ToString("N0", CultureInfo.GetCultureInfo("de-DE"))} angeben."));
            }
        }

        return problems;
    }
}
