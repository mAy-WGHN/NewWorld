namespace Portal.Core.StoreChecks;

public sealed record StoreCheckItemInput(string? Key, string? Text, bool Photo);

public sealed record StoreCheckSectionInput(string? Key, string? Title, string? Scope, string? Hint, IReadOnlyList<StoreCheckItemInput>? Items);

/// <summary>
/// The maintained points of the Filialcheck (decision 70). Every save is a new version; a check keeps the version it was started with. Keys are stable: a point that is
/// reworded keeps its key, a new one gets a random key that was never used, so stored answers and the statistics never change their meaning.
/// </summary>
public static class StoreCheckTemplate
{
    public const int MaxSections = 30;
    public const int MaxItemsPerSection = 60;
    public const int MaxTitle = 120;
    public const int MaxText = 300;

    public static (IReadOnlyList<StoreCheckSection> Sections, IReadOnlyList<StoreCheckProblem> Problems) Build(
        IReadOnlyList<StoreCheckSection> current, IReadOnlyList<StoreCheckSectionInput>? input)
    {
        var problems = new List<StoreCheckProblem>();
        var sections = new List<StoreCheckSection>();
        if (input is null || input.Count is 0 or > MaxSections || input.Any(s => s is null))
        {
            problems.Add(new("sections", $"Es braucht 1 bis {MaxSections} Abschnitte."));
            return (sections, problems);
        }

        var knownSections = current.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var knownItems = current.SelectMany(s => s.Items).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);

        // an existing key stays, a missing one is made up; an unknown or doubled key is a mistake of the client
        string? Key(string? given, HashSet<string> known, string prefix)
        {
            var key = string.IsNullOrEmpty(given) ? $"{prefix}{Guid.NewGuid():N}"[..9] : given;
            return (string.IsNullOrEmpty(given) || known.Contains(key)) && used.Add(key) ? key : null;
        }

        foreach (var (section, index) in input.Select((s, i) => (s, i)))
        {
            var field = $"sections[{index}]";
            var title = section.Title?.Trim() ?? "";
            var hint = string.IsNullOrWhiteSpace(section.Hint) ? null : section.Hint.Trim();
            var key = Key(section.Key, knownSections, "s");
            if (title.Length is 0 or > MaxTitle || hint?.Length > MaxText)
            {
                problems.Add(new(field, $"Jeder Abschnitt braucht eine Überschrift (höchstens {MaxTitle} Zeichen, Hinweis {MaxText})."));
            }

            if (!Enum.TryParse<StoreCheckScope>(section.Scope, ignoreCase: true, out var scope) || !Enum.IsDefined(scope))
            {
                problems.Add(new(field, "Unbekannte Filialart."));
            }

            if (section.Items is null || section.Items.Count is 0 or > MaxItemsPerSection || section.Items.Any(i => i is null))
            {
                problems.Add(new(field, $"Jeder Abschnitt braucht 1 bis {MaxItemsPerSection} Prüfpunkte."));
                continue;
            }

            var items = new List<StoreCheckItem>();
            foreach (var item in section.Items)
            {
                var text = item.Text?.Trim() ?? "";
                var itemKey = Key(item.Key, knownItems, "p");
                if (text.Length is 0 or > MaxText || itemKey is null)
                {
                    problems.Add(new(field, $"Jeder Prüfpunkt braucht einen Text (höchstens {MaxText} Zeichen) und darf nur einmal vorkommen."));
                    break;
                }

                items.Add(new(itemKey, text, item.Photo));
            }

            if (key is null)
            {
                problems.Add(new(field, "Unbekannter oder doppelter Abschnitt."));
                continue;
            }

            sections.Add(new(key, title, scope, hint, items));
        }

        if (problems.Count == 0 && new[] { StoreCheckType.Vaping, StoreCheckType.Kiosk }.Any(t => StoreCheckCatalog.SectionsFor(sections, t).Count == 0))
        {
            problems.Add(new("sections", "Jede Filialart braucht mindestens einen Abschnitt."));
        }

        return (sections, problems);
    }
}
