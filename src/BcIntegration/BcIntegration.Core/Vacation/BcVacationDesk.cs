namespace BcIntegration.Core.Vacation;

/// <summary>The vacation account of the current vacation year, as BC shows it.</summary>
public sealed record BcVacationBalance(decimal Days, decimal CarriedForward, decimal Correction, decimal Taken, decimal Pending, decimal Remaining);

/// <summary>One requested period. <c>Status</c>: <c>requested</c>, <c>supervisorApproved</c>, <c>approved</c> or <c>rejected</c>.</summary>
public sealed record BcOwnVacationRequest(DateOnly From, DateOnly To, decimal Days, string Status, string? RejectionReason);

public sealed record BcOwnVacation(BcVacationBalance Balance, IReadOnlyList<BcOwnVacationRequest> Requests);

public enum BcVacationRefusal
{
    Unknown = 0,
    UnknownPerson = 1,
    NotActive = 2,
    NoWorkdays = 3,
    InvalidPeriod = 4,
    Refused = 5,
    NotFound = 6,
    NotResponsible = 7,
    OwnRequest = 8,
    AlreadyDecided = 9,
    ReasonRequired = 10,
}

/// <summary>The vacation functions of BC that the HR tool uses: BC keeps the account and the requests; for approving see <see cref="IBcVacationApprovals"/>.</summary>
public interface IBcVacationDesk
{
    Task<(BcOwnVacation? Vacation, BcVacationRefusal? Refusal)> GetOwnAsync(string personnelNumber, CancellationToken cancellationToken);

    /// <summary>Creates the request in BC, which mails the approver. Never repeated automatically.</summary>
    Task<BcVacationRefusal?> RequestAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
