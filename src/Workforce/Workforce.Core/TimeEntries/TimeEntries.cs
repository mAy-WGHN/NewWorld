namespace Workforce.Core.TimeEntries;

/// <summary>
/// Privileges of the time stamps (class 2 data: they show when a person works and where). Everybody may see their own; looking at other
/// people is a separate privilege for HR (and whoever Access gives it to, scoped by store or person).
/// </summary>
public static class TimeEntryPrivileges
{
    public const string ReadOwn = "time:read-own";
    public const string Read = "time:read";
    public const string StampOwn = "time:stamp-own";

    /// <summary>The privileges with what they allow in plain words (German, shown in Access when roles are put together).</summary>
    public static readonly IReadOnlyList<(string Key, bool Scopable, string Description)> Catalog =
    [
        (ReadOwn, false, "Die eigenen Stempelzeiten je Monat ansehen (Kommen, Gehen, Filiale, Fahrten)."),
        (Read, true, "Die Stempelzeiten von Personen in der Reichweite je Monat ansehen (HR)."),
        (StampOwn, false, "Die eigene Zeit stempeln (Kommen, Gehen, Pause, Abfahrt, Ankunft), den Stand abfragen und einen Kommentar ergänzen."),
    ];
}

/// <summary>One time stamp as BC booked it (raw, without the break and correction rules of HR). No exit means the stamp is still open.</summary>
public sealed record TimeEntryLine(
    string WorkLocation,
    DateOnly EntryDate,
    TimeOnly EntryTime,
    DateOnly? ExitDate,
    TimeOnly? ExitTime,
    decimal Hours,
    bool IsTravel,
    bool AutoClosed,
    string Source);

/// <summary>Answer of BC (through BC Integration) for one person and month.</summary>
public abstract record TimeEntryResult
{
    public sealed record Found(IReadOnlyList<TimeEntryLine> Entries) : TimeEntryResult;

    /// <summary>BC does not know the personnel number.</summary>
    public sealed record UnknownPerson : TimeEntryResult;

    /// <summary>BC (or BC Integration) cannot answer right now.</summary>
    public sealed record Unavailable : TimeEntryResult;
}

/// <summary>Reads the stamps of a person for a month (<c>yyyy-MM</c>) from BC Integration, the only way to BC.</summary>
public interface ITimeEntryGateway
{
    Task<TimeEntryResult> GetMonthAsync(string personnelNumber, string month, CancellationToken cancellationToken);
}
