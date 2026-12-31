namespace BcIntegration.Core.Vacation;

/// <summary>
/// One vacation request with its state in both approval steps. <c>Status</c>: <c>requested</c>, <c>supervisorApproved</c>,
/// <c>approved</c> or <c>rejected</c>. <c>Id</c> and <c>RequestedAt</c> together name the request when it is decided.
/// <c>Days</c> is 0 for persons with flexible working time until HR enters the days in BC.
/// </summary>
public sealed record BcVacationApproval(
    Guid Id,
    string RequestedAt,
    string PersonnelNumber,
    string Name,
    string? WorkLocation,
    string? SupervisorNumber,
    string? SupervisorName,
    bool Flexible,
    string Status,
    DateOnly From,
    DateOnly To,
    decimal Days,
    string? SupervisorApprovedBy,
    string? FinalApprovedBy,
    string? RejectedBy,
    string? RejectionReason,
    string? Comment);

public enum BcApprovalStep
{
    Unknown = 0,
    Supervisor = 1,
    HumanResources = 2,
}

public sealed record BcVacationDecision(Guid RequestId, string RequestedAt, string ApproverNumber, BcApprovalStep Step, bool Approve, string? Reason);

/// <summary>
/// Approval of vacation in BC: first the supervisor of the employee card, then HR, which may also decide without the supervisor. BC checks the
/// supervisor; whether somebody belongs to HR is checked by the caller.
/// </summary>
public interface IBcVacationApprovals
{
    /// <summary>All open requests and the decided ones that end on or after <paramref name="from"/>; without a supervisor those of everybody.</summary>
    Task<IReadOnlyList<BcVacationApproval>> GetRequestsAsync(string? supervisorNumber, DateOnly from, CancellationToken cancellationToken);

    /// <summary>Decides in BC, which sends the mails. Never repeated automatically.</summary>
    Task<BcVacationRefusal?> DecideAsync(BcVacationDecision decision, CancellationToken cancellationToken);
}
