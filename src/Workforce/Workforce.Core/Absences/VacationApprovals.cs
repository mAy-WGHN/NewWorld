namespace Workforce.Core.Absences;

/// <summary>
/// A vacation request as BC keeps it (sensitive facts, never on the bus). <c>Status</c>: <c>requested</c>, <c>supervisorApproved</c>,
/// <c>approved</c> or <c>rejected</c>. <c>Id</c> and <c>RequestedAt</c> together name it when it is decided.
/// </summary>
public sealed record BcApprovalRequest(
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
    string? Comment)
{
    public const string Requested = "requested";
    public const string SupervisorApproved = "supervisorApproved";
}

public enum VacationApprovalStep
{
    Unknown = 0,
    Supervisor = 1,
    HumanResources = 2,
}

/// <summary>
/// What a person may do with a request: first the supervisor of the employee card in BC, then HR. HR may decide in both open states, so also
/// without the supervisor. Nobody decides their own request.
/// </summary>
public sealed record VacationApprovalRights(bool AsSupervisor, bool AsHumanResources, bool Waiting)
{
    public static VacationApprovalRights For(BcApprovalRequest request, string me, bool isSupervisor, bool isHumanResources)
    {
        if (string.Equals(request.PersonnelNumber, me, StringComparison.OrdinalIgnoreCase))
        {
            return new(false, false, false);
        }

        var requested = request.Status == BcApprovalRequest.Requested;
        var released = request.Status == BcApprovalRequest.SupervisorApproved;
        var asSupervisor = isSupervisor && requested && string.Equals(request.SupervisorNumber, me, StringComparison.OrdinalIgnoreCase);
        return new(asSupervisor, isHumanResources && (requested || released), asSupervisor || (isHumanResources && released));
    }
}

public abstract record VacationApprovalResult
{
    /// <summary><c>Requests</c> is empty after a decision.</summary>
    public sealed record Ok(IReadOnlyList<BcApprovalRequest> Requests) : VacationApprovalResult;

    public sealed record Refused(string Reason) : VacationApprovalResult;

    public sealed record Unavailable : VacationApprovalResult;
}

/// <summary>Both approval steps in BC; nothing is stored here.</summary>
public interface IVacationApprovalGateway
{
    /// <summary>Open requests and the decided ones that end on or after <paramref name="from"/>; without a supervisor those of everybody.</summary>
    Task<VacationApprovalResult> GetAsync(string? supervisorNumber, DateOnly from, CancellationToken cancellationToken);

    Task<VacationApprovalResult> DecideAsync(
        string approverNumber, Guid requestId, string requestedAt, VacationApprovalStep step, bool approve, string? reason, CancellationToken cancellationToken);
}
