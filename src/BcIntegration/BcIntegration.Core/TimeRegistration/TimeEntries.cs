namespace BcIntegration.Core.TimeRegistration;

/// <summary>
/// One time stamp (LS Central time registration) as read from Business Central. Times are local wall-clock times as BC stores them.
/// An entry without exit is still open (exit date and time are <c>null</c>). <c>Source</c> is BC's origin of the stamp:
/// <c>Original</c> (stamped), <c>Modified</c> or <c>New</c> (entered manually).
/// </summary>
public sealed record BcTimeEntry(
    string WorkLocation,
    DateOnly EntryDate,
    TimeOnly EntryTime,
    DateOnly? ExitDate,
    TimeOnly? ExitTime,
    decimal Hours,
    bool IsTravel,
    bool AutoClosed,
    string Source);

/// <summary>
/// Reads the raw stamps of one person from Business Central (implemented by the BC client). These are the stamps as booked, without the
/// break and correction rules of HR (monthly check). Test entries are not returned. Transient BC failures throw
/// <see cref="Errors.BcTransientFailureException"/>, permanent technical ones <see cref="Errors.BcTechnicalFailureException"/>.
/// </summary>
public interface IBcTimeEntrySource
{
    /// <summary>
    /// Stamps of the person whose entry date lies in <paramref name="from"/> to <paramref name="to"/> (inclusive), ordered by date and time.
    /// <c>null</c> if BC does not know the personnel number.
    /// </summary>
    Task<IReadOnlyList<BcTimeEntry>?> GetTimeEntriesAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
