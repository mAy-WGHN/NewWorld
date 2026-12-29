namespace Portal.Core.StoreChecks;

public sealed record StoreCheckMeasure(string? Action, string? Owner, DateOnly? Due, string? Success);

public sealed record StoreCheckFigure(string Key, decimal? Current, decimal? Previous);

/// <summary>Everything the auditor fills in. Stored as JSON; free texts are class 2 and stay in the Portal.</summary>
public sealed class StoreCheckContent
{
    public string? Contact { get; set; }

    /// <summary>Rating per item key: <c>ok</c>, <c>warn</c>, <c>bad</c> or <c>na</c>.</summary>
    public Dictionary<string, string> Answers { get; set; } = [];

    public Dictionary<string, string> ItemNotes { get; set; } = [];

    /// <summary>General remark per section key.</summary>
    public Dictionary<string, string> SectionNotes { get; set; } = [];

    public string? CurrentPeriod { get; set; }

    public string? ComparisonPeriod { get; set; }

    public List<StoreCheckFigure> Figures { get; set; } = [];

    public string? Strengths { get; set; }

    public string? Improvements { get; set; }

    /// <summary>Up to three measures, in the order of their priority.</summary>
    public List<StoreCheckMeasure> Measures { get; set; } = [];

    public DateOnly? FollowUp { get; set; }
}

public sealed record StoreCheckProblem(string Field, string Message);

public static class StoreCheckRules
{
    public const int MaxText = 2000;
    public const int MaxShortText = 200;
    public const int MaxMeasures = 3;
    public const int MaxPhotosPerKey = 3;
    public const int MaxPhotoBytes = 5 * 1024 * 1024;

    public static readonly IReadOnlySet<string> Ratings = new HashSet<string>(StringComparer.Ordinal) { "ok", "warn", "bad", "na" };

    public static bool IsValidVisitDate(DateOnly date, DateOnly today) => date <= today && date.Year >= 2000;

    public static StoreCheckType ParseType(string? text) =>
        Enum.TryParse<StoreCheckType>(text, ignoreCase: true, out var type) && Enum.IsDefined(type) ? type : StoreCheckType.Unknown;

    public static IReadOnlyList<StoreCheckProblem> Validate(StoreCheckContent content, IReadOnlyList<StoreCheckSection> template)
    {
        var problems = new List<StoreCheckProblem>();
        var items = template.SelectMany(s => s.Items).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        var sections = template.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);

        if (content.Answers.Any(a => !items.Contains(a.Key) || a.Value is null || !Ratings.Contains(a.Value)))
        {
            problems.Add(new("answers", "Unbekannter Prüfpunkt oder unbekannte Bewertung."));
        }

        if (content.ItemNotes.Keys.Any(k => !items.Contains(k)) || content.SectionNotes.Keys.Any(k => !sections.Contains(k)))
        {
            problems.Add(new("itemNotes", "Eine Anmerkung gehört zu keinem Prüfpunkt."));
        }

        var long2000 = content.ItemNotes.Values.Concat(content.SectionNotes.Values).Append(content.Strengths).Append(content.Improvements)
            .Concat(content.Measures.Select(m => m.Action)).Concat(content.Measures.Select(m => m.Success));
        var short200 = content.Measures.Select(m => m.Owner).Append(content.Contact).Append(content.CurrentPeriod).Append(content.ComparisonPeriod);
        if (long2000.Any(t => t?.Length > MaxText) || short200.Any(t => t?.Length > MaxShortText))
        {
            problems.Add(new("content", $"Ein Text ist zu lang (höchstens {MaxText} Zeichen, Namen und Zeiträume {MaxShortText})."));
        }

        if (content.Measures.Count > MaxMeasures)
        {
            problems.Add(new("measures", $"Höchstens {MaxMeasures} Maßnahmen."));
        }

        var figures = StoreCheckCatalog.Figures.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        if (content.Figures.Any(f => !figures.Contains(f.Key) || f.Current < 0 || f.Previous < 0) || content.Figures.Select(f => f.Key).Distinct().Count() != content.Figures.Count)
        {
            problems.Add(new("figures", "Kennzahlen sind unbekannt, doppelt oder negativ."));
        }

        return problems;
    }
}
