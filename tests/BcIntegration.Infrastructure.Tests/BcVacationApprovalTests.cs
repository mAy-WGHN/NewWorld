using BcIntegration.Core.Errors;
using BcIntegration.Core.Vacation;
using Microsoft.Extensions.DependencyInjection;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>Both approval steps through the web service <c>WGHNPortalVacation</c>.</summary>
public sealed class BcVacationApprovalTests
{
    private static readonly Guid RequestId = Guid.Parse("00000001-aaaa-4bbb-8ccc-000000000000");
    private const string RequestedAt = "2026-12-01T08:15:30.123Z";

    private static IBcVacationApprovals Approvals(BcTestHost bc) => bc.Services.GetRequiredService<IBcVacationApprovals>();

    private static BcVacationDecision Decision(string approver, BcApprovalStep step, bool approve = true, string? reason = null) =>
        new(RequestId, RequestedAt, approver, step, approve, reason);

    [Fact]
    public async Task Without_a_supervisor_the_requests_of_everybody_come_in_every_state()
    {
        await using var bc = BcTestHost.Start("vacation-approvals");

        var requests = await Approvals(bc).GetRequestsAsync(null, new DateOnly(2026, 10, 2), CancellationToken.None);

        requests.Select(r => r.Status).ShouldBe(["requested", "supervisorApproved", "supervisorApproved", "approved", "rejected"]);
        requests[0].Id.ShouldBe(RequestId);
        requests[0].RequestedAt.ShouldBe(RequestedAt);
        requests[0].SupervisorNumber.ShouldBe("10043");
        requests[0].SupervisorApprovedBy.ShouldBeNull();
        requests[2].SupervisorNumber.ShouldBeNull();
        requests[2].Flexible.ShouldBeTrue();
        var sent = bc.Server.LogEntries.Single().RequestMessage!.Body!;
        sent.ShouldContain("<supervisorNo></supervisorNo>");
        sent.ShouldContain("<fromDate>2026-10-02</fromDate>");
    }

    [Fact]
    public async Task A_supervisor_gets_only_the_requests_bc_assigns_to_them()
    {
        await using var bc = BcTestHost.Start("vacation-approvals");

        var requests = await Approvals(bc).GetRequestsAsync("10043", new DateOnly(2026, 10, 2), CancellationToken.None);

        requests.ShouldNotBeEmpty();
        requests.ShouldAllBe(r => r.SupervisorNumber == "10043");
    }

    [Theory]
    [InlineData(BcApprovalStep.Supervisor, "DecideAsSupervisor")]
    [InlineData(BcApprovalStep.HumanResources, "DecideAsHR")]
    public async Task Each_step_has_its_own_function_and_is_sent_once(BcApprovalStep step, string function)
    {
        await using var bc = BcTestHost.Start("vacation-approvals");

        (await Approvals(bc).DecideAsync(Decision("10044", step, approve: false, "Inventur <KW 5>"), CancellationToken.None)).ShouldBeNull();

        var sent = bc.Server.LogEntries.Single().RequestMessage!.Body!;
        sent.ShouldContain($"<{function} ");
        sent.ShouldContain($"<requestId>{RequestId:D}</requestId>");
        sent.ShouldContain($"<requestedAt>{RequestedAt}</requestedAt>");
        sent.ShouldContain("<approverNo>10044</approverNo>");
        sent.ShouldContain("<approve>false</approve>");
        sent.ShouldContain("<reason>Inventur &lt;KW 5&gt;</reason>");
    }

    [Theory]
    [InlineData("10050", BcVacationRefusal.UnknownPerson)]
    [InlineData("10051", BcVacationRefusal.NotFound)]
    [InlineData("10052", BcVacationRefusal.NotResponsible)]
    [InlineData("10053", BcVacationRefusal.OwnRequest)]
    [InlineData("10054", BcVacationRefusal.AlreadyDecided)]
    [InlineData("10055", BcVacationRefusal.ReasonRequired)]
    public async Task A_refusal_is_a_code(string approver, BcVacationRefusal expected)
    {
        await using var bc = BcTestHost.Start("vacation-approvals");

        (await Approvals(bc).DecideAsync(Decision(approver, BcApprovalStep.Supervisor), CancellationToken.None)).ShouldBe(expected);
    }

    [Fact]
    public async Task Without_the_web_service_in_bc_it_is_a_failure_and_not_an_empty_list()
    {
        await using var bc = BcTestHost.Start("time-clock");

        await Should.ThrowAsync<BcTechnicalFailureException>(() => Approvals(bc).GetRequestsAsync(null, new DateOnly(2026, 10, 2), CancellationToken.None));
    }
}
