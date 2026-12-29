namespace BcIntegration.Core.TimeRegistration;

/// <summary>The stamps the BC web service <c>Zeiterfassung.RegisterTime</c> knows (names are BC's).</summary>
public enum BcStampDirection
{
    Unknown = 0,
    In = 1,
    Out = 2,
    PauseStart = 3,
    PauseEnd = 4,
    TravelStart = 5,
    TravelEnd = 6,
}

/// <summary>Why BC refused. No text of BC is passed on (it names the person).</summary>
public enum BcClockRejection
{
    /// <summary>BC does not know the number or the person is not active.</summary>
    UnknownPerson = 1,

    /// <summary>The person may not use web time registration ("Allow Web Time Entry").</summary>
    NotAllowed = 2,

    /// <summary>No work location that is active for time registration.</summary>
    NoWorkLocation = 3,

    /// <summary>The stamp does not fit the current state (e.g. leaving without having come), or there is no entry to comment on.</summary>
    NotPossible = 4,
}

/// <summary>One stamp of today (or of yesterday, for work over midnight) as BC reports it. Times are local wall-clock times.</summary>
public sealed record BcClockEntry(string EntryTime, string? ExitTime, string WorkLocation, bool IsTravel, bool IsOpen);

/// <summary>What BC says about the person now. BC does not tell a break from the end of the day.</summary>
public sealed record BcClockDay(bool ClockedIn, bool Travelling, bool WorkedToday, IReadOnlyList<BcClockEntry> Entries);

/// <summary>
/// Time registration in Business Central for one person. No PIN is sent: the caller has already authenticated the person, and this
/// integration account is what BC trusts. Transient BC failures throw <see cref="Errors.BcTransientFailureException"/>, permanent technical
/// ones <see cref="Errors.BcTechnicalFailureException"/>. Writes are not repeated on unclear outcomes.
/// </summary>
public interface IBcTimeClock
{
    Task<(BcClockDay? Day, BcClockRejection? Rejection)> GetDayAsync(string personnelNumber, CancellationToken cancellationToken);

    Task<BcClockRejection?> StampAsync(string personnelNumber, BcStampDirection direction, CancellationToken cancellationToken);

    /// <summary>Appends a comment (at most 250 characters) to today's time record.</summary>
    Task<BcClockRejection?> CommentAsync(string personnelNumber, string comment, CancellationToken cancellationToken);
}

/// <summary>
/// One day as BC pays it (monthly check calculation): paid work without travel, paid travel, deducted or stamped break and paid absence, all
/// in hours. <c>Planned</c>: paid by the roster, not by the stamps.
/// </summary>
public sealed record BcPayDay(DateOnly Date, decimal Work, decimal Travel, decimal Break, decimal Absence, string? AbsenceType, bool Planned, bool Issue, string? Hint);

/// <summary>The salary period BC used for the month (up to today) and its days.</summary>
public sealed record BcPayMonth(DateOnly From, DateOnly To, IReadOnlyList<BcPayDay> Days);

public enum BcPayRefusal
{
    Unknown = 0,
    UnknownPerson = 1,
    NoSalaryPeriod = 2,
}

public interface IBcPayMonthSource
{
    Task<(BcPayMonth? Month, BcPayRefusal? Refusal)> GetPayMonthAsync(string personnelNumber, DateOnly month, CancellationToken cancellationToken);
}
