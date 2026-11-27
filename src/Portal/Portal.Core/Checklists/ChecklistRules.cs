namespace Portal.Core.Checklists;

public enum ChecklistKind
{
    Unknown = 0,
    Onboarding = 1,
    Offboarding = 2,
}

/// <summary>Who takes care of a point: the members of a named group, or the store managers of the store of the person.</summary>
public enum ChecklistResponsible
{
    Unknown = 0,
    Group = 1,
    StoreManager = 2,
}

public enum ChecklistItemState
{
    Open = 0,
    Done = 1,
}

public sealed record ChecklistProblem(string Field, string Message);

/// <summary>
/// Rules of the on- and offboarding lists (decision 53): the points of a template, the due date relative to the entry or exit date, and who gets a list
/// automatically (only people whose date lies on or after the start date the administration sets; empty = nobody, so the go-live does not create a list for
/// everybody who is already there).
/// </summary>
public static class ChecklistRules
{
    public const int MaxTitle = 200;
    public const int MaxDescription = 1000;
    public const int MaxNote = 500;
    public const int MinOffsetDays = -120;
    public const int MaxOffsetDays = 365;

    public static DateOnly DueOn(DateOnly reference, int offsetDays) => reference.AddDays(offsetDays);

    public static IReadOnlyList<ChecklistProblem> ValidateTemplateItem(ChecklistKind kind, string? title, string? description, ChecklistResponsible responsible, Guid? groupId, int offsetDays)
    {
        var problems = new List<ChecklistProblem>();
        if (kind is not (ChecklistKind.Onboarding or ChecklistKind.Offboarding))
        {
            problems.Add(new("kind", "Bitte Onboarding oder Offboarding wählen."));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            problems.Add(new("title", "Bitte einen Titel eintragen."));
        }
        else if (title.Trim().Length > MaxTitle)
        {
            problems.Add(new("title", $"Der Titel ist zu lang (höchstens {MaxTitle} Zeichen)."));
        }

        if (description is { } text && text.Trim().Length > MaxDescription)
        {
            problems.Add(new("description", $"Die Beschreibung ist zu lang (höchstens {MaxDescription} Zeichen)."));
        }

        switch (responsible)
        {
            case ChecklistResponsible.Group when groupId is null:
                problems.Add(new("groupId", "Bitte die Gruppe wählen, die den Punkt erledigt."));
                break;
            case ChecklistResponsible.StoreManager when groupId is not null:
                problems.Add(new("groupId", "Bei der Filialleitung wird keine Gruppe gewählt."));
                break;
            case ChecklistResponsible.Unknown:
                problems.Add(new("responsible", "Bitte wählen, wer den Punkt erledigt."));
                break;
        }

        if (offsetDays is < MinOffsetDays or > MaxOffsetDays)
        {
            problems.Add(new("dueOffsetDays", $"Die Frist liegt zwischen {MinOffsetDays} Tagen vor und {MaxOffsetDays} Tagen nach dem Datum."));
        }

        return problems;
    }

    /// <summary>
    /// The reference date (entry date for onboarding, exit date for offboarding) if this person gets this list automatically now, otherwise <c>null</c>: only with a
    /// start date, only for a date on or after it, only once, and nobody who has already left gets an onboarding list.
    /// </summary>
    public static DateOnly? AutomaticReference(ChecklistKind kind, DateOnly? entry, DateOnly? exit, DateOnly? autoFrom, bool alreadyHasList, DateOnly today)
    {
        if (alreadyHasList || autoFrom is not { } from)
        {
            return null;
        }

        var reference = kind == ChecklistKind.Onboarding ? entry : exit;
        if (reference is not { } date || date < from)
        {
            return null;
        }

        return kind == ChecklistKind.Onboarding && exit is { } left && left < today ? null : date;
    }

    public static (int Done, int Total, int Overdue) Progress(IEnumerable<(ChecklistItemState State, DateOnly DueOn)> items, DateOnly today)
    {
        var list = items.ToList();
        return (list.Count(i => i.State == ChecklistItemState.Done), list.Count, list.Count(i => i.State == ChecklistItemState.Open && i.DueOn < today));
    }
}
