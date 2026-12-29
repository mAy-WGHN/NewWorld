using BcIntegration.Core.Vacation;
using Microsoft.Extensions.DependencyInjection;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>Vacation accounts and absence requests from the extension pages <c>vacationAccounts</c> and <c>vacationRequests</c>: mapping, filters, normalisation.</summary>
public class BcVacationTests
{
    private static IBcVacationSource Source(BcTestHost bc) => bc.Services.GetRequiredService<IBcVacationSource>();

    [Fact]
    public async Task Accounts_are_read_for_every_year_oldest_first_with_the_values_bc_calculated()
    {
        await using var bc = BcTestHost.Start("vacation");

        var accounts = await Source(bc).GetAccountsAsync("10042", CancellationToken.None);

        accounts.ShouldNotBeNull();
        accounts.Select(a => a.ValidFrom.Year).ShouldBe([2025, 2026]);
        accounts[1].ShouldBe(new BcVacationAccount(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 30m, 2m, 1m, 12m, 3m, 18m));
    }

    [Fact]
    public async Task Requests_of_a_year_are_sorted_with_their_status_and_empty_values_become_null()
    {
        await using var bc = BcTestHost.Start("vacation");

        var requests = await Source(bc).GetRequestsAsync("10042", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        requests.ShouldNotBeNull();
        requests.Select(r => r.ApprovalStatus).ShouldBe(["Final_Approved", "Rejected", "Requested"]);
        requests[0].Confirmed.ShouldBeTrue();
        requests[0].RejectionReason.ShouldBeNull(); // BC sends ""
        requests[0].RequestedAt.ShouldBeNull(); // BC sends 0001-01-01
        requests[1].RejectionReason.ShouldBe("Sommerferien Personalmangel");
        requests[2].ShouldBe(new BcVacationRequest(
            "URLAUB", new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 23), 3m, false, "Requested", null, new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task Unknown_personnel_number_is_null_and_no_vacation_data_is_asked_for()
    {
        await using var bc = BcTestHost.Start("vacation");

        var accounts = await Source(bc).GetAccountsAsync("99999", CancellationToken.None);
        var requests = await Source(bc).GetRequestsAsync("99999", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        accounts.ShouldBeNull();
        requests.ShouldBeNull();
        bc.Server.LogEntries.Count(l => !l.RequestMessage!.Path.EndsWith("/staffEmployees", StringComparison.Ordinal)).ShouldBe(0);
    }

    [Fact]
    public async Task Requests_use_the_extension_paths_and_the_bc_token()
    {
        await using var bc = BcTestHost.Start("vacation");

        await Source(bc).GetAccountsAsync("10042", CancellationToken.None);

        var requests = bc.Server.LogEntries.Select(l => l.RequestMessage!).ToList();
        requests.Select(r => r.Path).ShouldBe(
            ["/wghn/inventory/v1.0/companies(test-company)/staffEmployees", "/wghn/inventory/v1.0/companies(test-company)/vacationAccounts"]);
        requests.ShouldAllBe(r => r.Headers!["Authorization"].Single().StartsWith("Bearer token-", StringComparison.Ordinal));
    }
}
