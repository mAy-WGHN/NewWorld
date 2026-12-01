using System.Globalization;

namespace Portal.Core.ItChecks;

/// <summary>The result of the complete virus scan, as the person confirms it.</summary>
public enum ItScanResult
{
    Unknown = 0,
    Clean = 1,
    ThreatFound = 2,
}

/// <summary>The result of the update of software, operating system and drivers.</summary>
public enum ItUpdateResult
{
    Unknown = 0,
    UpToDate = 1,
    Problems = 2,
}

/// <summary>What the IT did with a confirmation that needs attention: <c>None</c> (nothing to do), <c>Open</c>, <c>Resolved</c> (with a note).</summary>
public enum ItReviewState
{
    None = 0,
    Open = 1,
    Resolved = 2,
}

/// <summary>A problem with one field of a request (the field in camel case, a plain German message).</summary>
public sealed record ItCheckProblem(string Field, string Message);

/// <summary>The settings the IT makes: whether reminders run, on which day they begin and by which day of the month the check is due.</summary>
public sealed record ItCheckSettings(bool Enabled, int ReminderDay, int DueDay);

/// <summary>
/// Rules of the monthly IT security check of the Head Office (decision 57): one confirmation per person and calendar month (complete virus scan, updates of software,
/// operating system and drivers, two screenshots), reminders by a fixed schedule, and a note when something needs the attention of the IT.
/// </summary>
public static class ItCheckRules
{
    public const int MaxNote = 1000;

    /// <summary>Latest day of the month that can be chosen (every month has it).</summary>
    public const int LastSettableDay = 28;

    /// <summary>After the due day: a reminder every three days, at most this many reminders all in all (reminder day, due day, +3, +6).</summary>
    public static readonly IReadOnlyList<int> FollowUpOffsets = [0, 3, 6];

    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>Reads "2026-10" as the first day of that month.</summary>
    public static bool TryParseMonth(string? text, out DateOnly month)
    {
        month = default;
        if (text is null || text.Length != 7 || text[4] != '-' || !int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || !int.TryParse(text.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) || year is < 2000 or > 2200 || m is < 1 or > 12)
        {
            return false;
        }

        month = new DateOnly(year, m, 1);
        return true;
    }

    public static string FormatMonth(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static ItScanResult ParseScan(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "clean" => ItScanResult.Clean,
        "threatfound" => ItScanResult.ThreatFound,
        _ => ItScanResult.Unknown,
    };

    public static ItUpdateResult ParseUpdates(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "uptodate" => ItUpdateResult.UpToDate,
        "problems" => ItUpdateResult.Problems,
        _ => ItUpdateResult.Unknown,
    };

    /// <summary>A threat or a problem with the updates: the IT has to look at it.</summary>
    public static bool NeedsAttention(ItScanResult scan, ItUpdateResult updates) => scan == ItScanResult.ThreatFound || updates == ItUpdateResult.Problems;

    /// <summary>
    /// The IT has to look at an entry: the person reported a threat or a problem, or the IT itself flagged it after looking at the screenshots (<see cref="ItReviewState.Open"/>),
    /// or it was handled and is shown as such (<see cref="ItReviewState.Resolved"/>).
    /// </summary>
    public static bool NeedsHandling(ItScanResult scan, ItUpdateResult updates, ItReviewState review) => NeedsAttention(scan, updates) || review != ItReviewState.None;

    /// <summary>
    /// What a confirmation needs: both results chosen (there is no "not done": it is only confirmed once it is done), both screenshots, and a short note when
    /// something needs attention.
    /// </summary>
    public static IReadOnlyList<ItCheckProblem> ValidateSubmission(ItScanResult scan, ItUpdateResult updates, string? note, bool hasScanImage, bool hasUpdatesImage)
    {
        var problems = new List<ItCheckProblem>();
        if (scan == ItScanResult.Unknown)
        {
            problems.Add(new("scan", "Bitte das Ergebnis des Virenscans auswählen."));
        }

        if (updates == ItUpdateResult.Unknown)
        {
            problems.Add(new("updates", "Bitte das Ergebnis der Updates auswählen."));
        }

        if (!hasScanImage)
        {
            problems.Add(new("scanImageId", "Bitte einen Screenshot vom Ergebnis des Virenscans hochladen."));
        }

        if (!hasUpdatesImage)
        {
            problems.Add(new("updatesImageId", "Bitte einen Screenshot vom Stand der Updates hochladen."));
        }

        if (note is { } text && text.Trim().Length > MaxNote)
        {
            problems.Add(new("note", $"Die Notiz ist zu lang (höchstens {MaxNote} Zeichen)."));
        }
        else if (NeedsAttention(scan, updates) && string.IsNullOrWhiteSpace(note))
        {
            problems.Add(new("note", "Bitte kurz beschreiben, was aufgefallen ist, damit die IT sich darum kümmern kann."));
        }

        return problems;
    }

    public static ItReviewState ParseReview(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "none" => ItReviewState.None,
        "open" => ItReviewState.Open,
        "resolved" => ItReviewState.Resolved,
        _ => (ItReviewState)(-1),
    };

    /// <summary>
    /// What the IT may do with an entry (it can change everything, in both directions): both results chosen, notes not too long, and a state that fits: a threat or a problem
    /// cannot be "no handling needed" (it is open or handled), and an entry the IT opens although the person found nothing needs a note that says why.
    /// </summary>
    public static IReadOnlyList<ItCheckProblem> ValidateEdit(ItScanResult scan, ItUpdateResult updates, string? note, ItReviewState review, string? reviewNote)
    {
        var problems = new List<ItCheckProblem>();
        if (scan == ItScanResult.Unknown)
        {
            problems.Add(new("scan", "Bitte das Ergebnis des Virenscans auswählen."));
        }

        if (updates == ItUpdateResult.Unknown)
        {
            problems.Add(new("updates", "Bitte das Ergebnis der Updates auswählen."));
        }

        if (note is { } text && text.Trim().Length > MaxNote)
        {
            problems.Add(new("note", $"Die Notiz ist zu lang (höchstens {MaxNote} Zeichen)."));
        }

        if (review is not (ItReviewState.None or ItReviewState.Open or ItReviewState.Resolved))
        {
            problems.Add(new("review", "Bitte den Stand wählen: keine Bearbeitung nötig, braucht Aufmerksamkeit oder erledigt."));
        }
        else if (scan != ItScanResult.Unknown && updates != ItUpdateResult.Unknown)
        {
            if (NeedsAttention(scan, updates) && review == ItReviewState.None)
            {
                problems.Add(new("review", "Bei einer Bedrohung oder einem Problem muss der Stand „braucht Aufmerksamkeit“ oder „erledigt“ sein."));
            }
            else if (review == ItReviewState.Open && !NeedsAttention(scan, updates) && string.IsNullOrWhiteSpace(reviewNote))
            {
                problems.Add(new("reviewNote", "Bitte kurz beschreiben, was aufgefallen ist."));
            }
        }

        if (reviewNote is { } remark && remark.Trim().Length > MaxNote)
        {
            problems.Add(new("reviewNote", $"Die Notiz der IT ist zu lang (höchstens {MaxNote} Zeichen)."));
        }

        return problems;
    }

    public static IReadOnlyList<ItCheckProblem> ValidateSettings(int reminderDay, int dueDay)
    {
        var problems = new List<ItCheckProblem>();
        if (reminderDay is < 1 or > LastSettableDay)
        {
            problems.Add(new("reminderDay", $"Der Erinnerungstag muss zwischen 1 und {LastSettableDay} liegen."));
        }

        if (dueDay is < 1 or > LastSettableDay)
        {
            problems.Add(new("dueDay", $"Der Fälligkeitstag muss zwischen 1 und {LastSettableDay} liegen."));
        }
        else if (problems.Count == 0 && dueDay < reminderDay)
        {
            problems.Add(new("dueDay", "Der Fälligkeitstag darf nicht vor dem Erinnerungstag liegen."));
        }

        return problems;
    }

    public static DateOnly DueOn(DateOnly month, int dueDay) => new(month.Year, month.Month, Math.Clamp(dueDay, 1, LastSettableDay));

    public static bool IsOverdue(DateOnly month, int dueDay, DateOnly today) => today > DueOn(month, dueDay);

    /// <summary>The days of the reminders of a month: the reminder day, the due day, then every three days (only days inside the month, no day twice).</summary>
    public static IReadOnlyList<DateOnly> ReminderDates(DateOnly month, ItCheckSettings settings)
    {
        var due = DueOn(month, settings.DueDay);
        var days = new List<DateOnly> { DueOn(month, settings.ReminderDay) };
        days.AddRange(FollowUpOffsets.Select(o => due.AddDays(o)));
        return [.. days.Where(d => d.Month == month.Month && d.Year == month.Year).Distinct().Order()];
    }

    /// <summary>
    /// The reminder that is due today: the latest one whose day has come and that is not skipped by one that already went out (<paramref name="sentKeys"/> are the
    /// indexes in <see cref="ReminderDates"/>). <c>null</c>: nothing to send.
    /// </summary>
    public static int? ReminderDue(DateOnly month, ItCheckSettings settings, DateOnly today, IReadOnlyCollection<int> sentKeys)
    {
        var dates = ReminderDates(month, settings);
        var highestSent = sentKeys.Count == 0 ? -1 : sentKeys.Max();
        int? due = null;
        for (var i = 0; i < dates.Count; i++)
        {
            if (dates[i] <= today && i > highestSent)
            {
                due = i;
            }
        }

        return due;
    }
}
