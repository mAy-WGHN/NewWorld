namespace Workforce.Core.Absences;

/// <summary>The vacation account of the current vacation year, as BC shows it.</summary>
public sealed record BcBalance(decimal Days, decimal CarriedForward, decimal Correction, decimal Taken, decimal Pending, decimal Remaining);

/// <summary>One requested period. <c>Status</c>: <c>requested</c>, <c>supervisorApproved</c>, <c>approved</c> or <c>rejected</c>.</summary>
public sealed record BcRequest(DateOnly From, DateOnly To, decimal Days, string Status, string? RejectionReason);

public sealed record OwnVacation(BcBalance Balance, IReadOnlyList<BcRequest> Requests);

public abstract record OwnVacationResult
{
    /// <summary><c>Vacation</c> is empty after filing a request.</summary>
    public sealed record Ok(OwnVacation? Vacation = null) : OwnVacationResult;

    public sealed record Refused(string Reason) : OwnVacationResult;

    public sealed record Unavailable : OwnVacationResult;
}

/// <summary>Vacation that BC keeps (account and requests); nothing of it is stored here.</summary>
public interface IOwnVacationGateway
{
    Task<OwnVacationResult> GetAsync(string personnelNumber, CancellationToken cancellationToken);

    Task<OwnVacationResult> RequestAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
