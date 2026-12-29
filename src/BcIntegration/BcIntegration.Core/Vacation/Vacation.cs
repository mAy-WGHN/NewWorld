namespace BcIntegration.Core.Vacation;

/// <summary>
/// Vacation account of one vacation year as Business Central keeps it (HR tool rules): <c>Remaining = VacationDays + CarriedForward + Correction - Taken - Pending</c>.
/// Taken counts confirmed and finally approved requests, pending counts requests that are still open (requested or approved by the supervisor only).
/// </summary>
public sealed record BcVacationAccount(
    DateOnly ValidFrom,
    DateOnly ValidTo,
    decimal VacationDays,
    decimal CarriedForward,
    decimal Correction,
    decimal Taken,
    decimal Pending,
    decimal Remaining);

/// <summary>
/// An absence entry of a person in BC with its approval status. <c>ApprovalStatus</c> is BC's status as sent
/// (<c>Requested</c>, <c>Supervisor_Approved</c>, <c>Final_Approved</c>, <c>Rejected</c>); <c>AbsenceType</c> is the BC absence code.
/// </summary>
public sealed record BcVacationRequest(
    string AbsenceType,
    DateOnly DateFrom,
    DateOnly DateTo,
    decimal VacationDays,
    bool Confirmed,
    string ApprovalStatus,
    string? RejectionReason,
    DateTimeOffset? RequestedAt);

/// <summary>
/// Reads vacation accounts and absence requests of one person from Business Central (implemented by the BC client). BC leads these data;
/// nothing is stored here. <c>null</c> means BC does not know the personnel number. Transient BC failures throw
/// <see cref="Errors.BcTransientFailureException"/>, permanent technical ones <see cref="Errors.BcTechnicalFailureException"/>.
/// </summary>
public interface IBcVacationSource
{
    /// <summary>All vacation years of the person in BC, oldest first.</summary>
    Task<IReadOnlyList<BcVacationAccount>?> GetAccountsAsync(string personnelNumber, CancellationToken cancellationToken);

    /// <summary>Absence entries whose period touches <paramref name="from"/> to <paramref name="to"/> (inclusive), ordered by start date.</summary>
    Task<IReadOnlyList<BcVacationRequest>?> GetRequestsAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
