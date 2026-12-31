using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;
using BcIntegration.Core.Vacation;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Both approval steps through the web service <c>WGHNPortalVacation</c> (extension "WGHN Inventur API", from version 1.4.0.0).</summary>
public sealed partial class BcClient : IBcVacationApprovals
{
    private const string PortalVacationCodeunit = "WGHNPortalVacation";

    private static readonly string[] ApprovalStatuses = ["requested", "supervisorApproved", "approved", "rejected"];

    public async Task<IReadOnlyList<BcVacationApproval>> GetRequestsAsync(string? supervisorNumber, DateOnly from, CancellationToken cancellationToken)
    {
        var call = await CallCodeunitAsync(PortalVacationCodeunit, "GetRequests", cancellationToken,
            ("supervisorNo", supervisorNumber ?? string.Empty), ("fromDate", Iso(from)));
        if (call.Rejection is not null || Parse<ApprovalListDto>(call.Value) is not { Success: true, Requests: { } requests })
        {
            throw new BcTechnicalFailureException("BcUnknownRefusal");
        }

        return [.. requests.Select(r => r is { Id: { } id, RequestedAt.Length: > 0, EmployeeNo.Length: > 0, From: { } start, To: { } end, Status: { } status } && ApprovalStatuses.Contains(status)
            ? new BcVacationApproval(
                id, r.RequestedAt, r.EmployeeNo, Blank(r.EmployeeName) ?? r.EmployeeNo, Blank(r.WorkLocation), Blank(r.SupervisorNo), Blank(r.SupervisorName),
                r.Flexible, status, start, end, r.Days, Blank(r.SupervisorApprovedBy), Blank(r.FinalApprovedBy), Blank(r.RejectedBy), Blank(r.RejectionReason), Blank(r.Comment))
            : throw new BcTechnicalFailureException("BcInvalidResponse"))];
    }

    public async Task<BcVacationRefusal?> DecideAsync(BcVacationDecision decision, CancellationToken cancellationToken)
    {
        var function = decision.Step switch
        {
            BcApprovalStep.Supervisor => "DecideAsSupervisor",
            BcApprovalStep.HumanResources => "DecideAsHR",
            _ => throw new ArgumentOutOfRangeException(nameof(decision)),
        };
        var call = await CallCodeunitAsync(PortalVacationCodeunit, function, cancellationToken,
            ("requestId", decision.RequestId.ToString("D")), ("requestedAt", decision.RequestedAt), ("approverNo", decision.ApproverNumber),
            ("approve", decision.Approve ? "true" : "false"), ("reason", decision.Reason ?? string.Empty));
        if (call.Rejection is { } refused)
        {
            return refused == BcClockRejection.UnknownPerson ? BcVacationRefusal.UnknownPerson : BcVacationRefusal.Refused;
        }

        var answer = Parse<ClockAnswerDto>(call.Value);
        return answer.Success ? null : answer.Message switch
        {
            "EMPLOYEE_ERROR" => BcVacationRefusal.UnknownPerson,
            "NOT_FOUND" => BcVacationRefusal.NotFound,
            "NOT_RESPONSIBLE" => BcVacationRefusal.NotResponsible,
            "OWN_REQUEST" => BcVacationRefusal.OwnRequest,
            "ALREADY_DECIDED" => BcVacationRefusal.AlreadyDecided,
            "REASON_REQUIRED" => BcVacationRefusal.ReasonRequired,
            _ => BcVacationRefusal.Refused,
        };
    }

    private sealed record ApprovalListDto(bool Success, List<ApprovalDto>? Requests);

    private sealed record ApprovalDto(
        Guid? Id, string? RequestedAt, string? EmployeeNo, string? EmployeeName, string? WorkLocation, string? SupervisorNo, string? SupervisorName,
        bool Flexible, string? Status, DateOnly? From, DateOnly? To, decimal Days, string? SupervisorApprovedBy, string? FinalApprovedBy, string? RejectedBy,
        string? RejectionReason, string? Comment);
}
