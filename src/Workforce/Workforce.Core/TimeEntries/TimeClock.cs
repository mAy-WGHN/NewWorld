namespace Workforce.Core.TimeEntries;

/// <summary>The stamps of the time clock (the names are those of BC).</summary>
public enum StampDirection
{
    Unknown = 0,
    In = 1,
    Out = 2,
    PauseStart = 3,
    PauseEnd = 4,
    TravelStart = 5,
    TravelEnd = 6,
}

/// <summary>One stamp of today (or yesterday, for work over midnight). Times are local wall-clock times as BC books them.</summary>
public sealed record ClockEntry(string EntryTime, string? ExitTime, string WorkLocation, bool IsTravel, bool IsOpen);

/// <summary>The state of the person now. BC does not tell a break from the end of the day.</summary>
public sealed record ClockDay(bool ClockedIn, bool Travelling, bool WorkedToday, IReadOnlyList<ClockEntry> Entries)
{
    /// <summary>The last stamp was "Pause Start" in the portal and BC still shows it that way (see <see cref="ClockPause"/>).</summary>
    public bool OnBreak { get; init; }
}

/// <summary>
/// BC has no break: "Pause Start" only closes the stamp, like "Gehen". The portal therefore remembers when it started a break. The memory
/// counts only while BC agrees: nothing is running and the last working stamp of today ended at that time. A break started elsewhere
/// (HR tool, terminal) is shown as signed off.
/// </summary>
public static class ClockPause
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(2);

    /// <param name="day">What BC says now.</param>
    /// <param name="startedAt">When the portal started the break, local time; <c>null</c> if it did not.</param>
    /// <param name="now">The local time now.</param>
    public static bool IsOnBreak(ClockDay day, DateTime? startedAt, DateTime now)
    {
        if (startedAt is not { } started || day.ClockedIn || day.Travelling || DateOnly.FromDateTime(started) != DateOnly.FromDateTime(now))
        {
            return false;
        }

        var lastExit = day.Entries.LastOrDefault(e => !e.IsTravel)?.ExitTime;
        return TimeOnly.TryParseExact(lastExit, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var exit)
            && (exit.ToTimeSpan() - started.TimeOfDay).Duration() <= Tolerance;
    }
}

/// <summary>Answer of BC (through BC Integration) to a call of the time clock.</summary>
public abstract record ClockResult
{
    /// <summary>Done. <c>Day</c> is set for the status query only.</summary>
    public sealed record Ok(ClockDay? Day = null) : ClockResult;

    /// <summary>BC refused; <c>Reason</c> is a code without personal data (UnknownPerson, NotAllowed, NoWorkLocation, NotPossible).</summary>
    public sealed record Refused(string Reason) : ClockResult;

    /// <summary>BC cannot be reached; for a stamp the outcome is then unclear.</summary>
    public sealed record Unavailable : ClockResult;
}

/// <summary>Time registration in BC through BC Integration (the only way to BC).</summary>
public interface ITimeClockGateway
{
    /// <summary>Paid hours per day of the month (<c>yyyy-MM</c>), calculated by BC.</summary>
    Task<PayMonthResult> GetPayMonthAsync(string personnelNumber, string month, CancellationToken cancellationToken);

    Task<ClockResult> GetDayAsync(string personnelNumber, CancellationToken cancellationToken);

    Task<ClockResult> StampAsync(string personnelNumber, StampDirection direction, CancellationToken cancellationToken);

    Task<ClockResult> CommentAsync(string personnelNumber, string comment, CancellationToken cancellationToken);
}

/// <summary>One day as BC pays it, in hours; see the monthly check of BC. <c>Planned</c>: paid by the roster, not by the stamps.</summary>
public sealed record PayDay(DateOnly Date, decimal Work, decimal Travel, decimal Break, decimal Absence, string? AbsenceType, bool Planned, bool Issue, string? Hint);

/// <summary>The salary period BC used for the month (up to today) and its days.</summary>
public sealed record PayMonth(DateOnly From, DateOnly To, IReadOnlyList<PayDay> Days);

public abstract record PayMonthResult
{
    public sealed record Found(PayMonth Month) : PayMonthResult;

    /// <summary>BC does not know the person or has no salary period for them.</summary>
    public sealed record Refused(string Reason) : PayMonthResult;

    public sealed record Unavailable : PayMonthResult;
}
