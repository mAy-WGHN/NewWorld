namespace Portal.Core.Closing;

/// <summary>A problem with a field of a module (the field and a message for the person).</summary>
public sealed record ClosingProblem(string Field, string Message);

/// <summary>A point of a checklist module, as frozen in a run.</summary>
public sealed record ClosingSnapshotItem(Guid Id, string Title, string? Hint);

/// <summary>A module as frozen when a run starts: later changes of the module do not change a run that is under way.</summary>
public sealed record ClosingSnapshotModule(Guid Id, string Name, string Kind, string? EmbeddedKey, IReadOnlyList<ClosingSnapshotItem> Items);

/// <summary>Something that still has to be done before a run can be completed (<c>Title</c> is empty for an embedded module as a whole).</summary>
public sealed record ClosingOpenPoint(string ModuleName, string? Title);

/// <summary>The embedded forms a module can show (an entry here and in the component register of the frontend is all a new type needs).</summary>
public static class ClosingEmbeddedTypes
{
    public const string ChangeCount = "change-count";
    public const string LotteryStock = "lottery-stock";
    public const string MoneyCount = "money-count";

    /// <summary>The drawn signature of the person who closes: always the last step, and only after everything else is done.</summary>
    public const string Signature = "signature";

    public static readonly IReadOnlyList<(string Key, string Label)> All =
        [(ChangeCount, "Wechselgeld zählen"), (LotteryStock, "Losbestand erfassen"), (MoneyCount, "Geldzählung (Scheine)"), (Signature, "Unterschrift (immer der letzte Schritt)")];

    public static bool Exists(string? key) => All.Any(t => t.Key == key);

    public static string Label(string key) => All.FirstOrDefault(t => t.Key == key).Label ?? key;
}

/// <summary>
/// The closing of a store (Ladenschluss-Wizard, concept in <c>docs/ladenschluss.md</c>): modules (checklists or embedded forms) are shown or hidden per store,
/// <b>every module that is shown is mandatory</b>. A run per store and local day freezes the modules when it starts; it is complete when every point is
/// ticked and every embedded module is done (derived from its own data, for example "counted today").
/// </summary>
public static class ClosingRules
{
    public const string ChecklistKind = "Checklist";
    public const string EmbeddedKind = "Embedded";

    public const int MaxNameLength = 100;
    public const int MaxTitleLength = 200;
    public const int MaxHintLength = 500;
    public const int MaxItems = 50;

    /// <summary>How long a run is kept (days); older runs are deleted.</summary>
    public const int RetentionDays = 365;

    public static bool IsSignature(string? embeddedKey) => embeddedKey == ClosingEmbeddedTypes.Signature;

    /// <summary>The signature module is always last, whatever its position is; the rest keeps its order.</summary>
    public static List<T> SignatureLast<T>(IEnumerable<T> modules, Func<T, string?> embeddedKey) => [.. modules.OrderBy(m => IsSignature(embeddedKey(m)) ? 1 : 0)];

    public static bool IsKind(string? kind) => kind is ChecklistKind or EmbeddedKind;

    /// <summary>
    /// Checks a module before it is saved: a name; a checklist has one to <see cref="MaxItems"/> points with a title (the hint is optional) and no embedded
    /// type; an embedded module has a known type and no points.
    /// </summary>
    public static IReadOnlyList<ClosingProblem> Validate(string? name, string? kind, string? embeddedKey, IReadOnlyList<(string? Title, string? Hint)>? items)
    {
        var problems = new List<ClosingProblem>();
        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add(new("name", "Bitte einen Namen angeben."));
        }
        else if (name.Trim().Length > MaxNameLength)
        {
            problems.Add(new("name", $"Der Name darf höchstens {MaxNameLength} Zeichen lang sein."));
        }

        if (!IsKind(kind))
        {
            problems.Add(new("kind", "Bitte die Art des Moduls angeben (Checkliste oder eingebettetes Formular)."));
            return problems;
        }

        var points = items ?? [];
        if (kind == EmbeddedKind)
        {
            if (!ClosingEmbeddedTypes.Exists(embeddedKey))
            {
                problems.Add(new("embeddedKey", "Dieses Formular gibt es nicht."));
            }

            if (points.Count > 0)
            {
                problems.Add(new("items", "Ein eingebettetes Formular hat keine eigenen Punkte."));
            }

            return problems;
        }

        if (!string.IsNullOrWhiteSpace(embeddedKey))
        {
            problems.Add(new("embeddedKey", "Eine Checkliste hat kein eingebettetes Formular."));
        }

        if (points.Count == 0)
        {
            problems.Add(new("items", "Bitte mindestens einen Punkt angeben."));
        }
        else if (points.Count > MaxItems)
        {
            problems.Add(new("items", $"Ein Modul darf höchstens {MaxItems} Punkte haben."));
        }

        for (var i = 0; i < points.Count; i++)
        {
            var (title, hint) = points[i];
            if (string.IsNullOrWhiteSpace(title))
            {
                problems.Add(new($"items[{i}].title", "Bitte einen Titel angeben."));
            }
            else if (title.Trim().Length > MaxTitleLength)
            {
                problems.Add(new($"items[{i}].title", $"Der Titel darf höchstens {MaxTitleLength} Zeichen lang sein."));
            }

            if (hint is not null && hint.Trim().Length > MaxHintLength)
            {
                problems.Add(new($"items[{i}].hint", $"Der Hinweis darf höchstens {MaxHintLength} Zeichen lang sein."));
            }
        }

        return problems;
    }

    /// <summary>
    /// What is still open in a run: every point not ticked and every embedded module that is not done. <paramref name="embeddedDone"/> tells for an embedded
    /// key whether its own data says it is done (a key it does not know counts as not done). Empty means the run can be completed.
    /// </summary>
    /// <summary>Whether everything except the signature is done: only then the signature can be given.</summary>
    public static bool ReadyToSign(IReadOnlyList<ClosingSnapshotModule> modules, IReadOnlySet<Guid> ticked, Func<string, bool> embeddedDone) =>
        Open([.. modules.Where(m => !IsSignature(m.EmbeddedKey))], ticked, embeddedDone).Count == 0;

    public static IReadOnlyList<ClosingOpenPoint> Open(IReadOnlyList<ClosingSnapshotModule> modules, IReadOnlySet<Guid> ticked, Func<string, bool> embeddedDone)
    {
        var open = new List<ClosingOpenPoint>();
        foreach (var module in modules)
        {
            if (module.Kind == EmbeddedKind)
            {
                if (module.EmbeddedKey is null || !embeddedDone(module.EmbeddedKey))
                {
                    open.Add(new(module.Name, null));
                }

                continue;
            }

            open.AddRange(module.Items.Where(i => !ticked.Contains(i.Id)).Select(i => new ClosingOpenPoint(module.Name, i.Title)));
        }

        return open;
    }
}
