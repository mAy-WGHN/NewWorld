using BcIntegration.Core.TimeRegistration;
using Microsoft.Extensions.DependencyInjection;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>Raw stamps from the extension pages <c>staffEmployees</c> and <c>timeEntries</c>: ID mapping, filters, normalisation.</summary>
public class BcTimeEntryTests
{
    private static IBcTimeEntrySource Source(BcTestHost bc) => bc.Services.GetRequiredService<IBcTimeEntrySource>();

    [Fact]
    public async Task Stamps_are_read_under_the_time_entry_id_sorted_without_test_entries()
    {
        await using var bc = BcTestHost.Start("time-entries");

        var entries = await Source(bc).GetTimeEntriesAsync("10042", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        entries.ShouldNotBeNull();
        entries.Select(e => (e.EntryDate, e.EntryTime)).ShouldBe(
        [
            (new DateOnly(2026, 12, 1), new TimeOnly(8, 0)),
            (new DateOnly(2026, 12, 1), new TimeOnly(18, 0)),
            (new DateOnly(2026, 12, 2), new TimeOnly(7, 55)),
        ]);
        entries[0].ShouldBe(new BcTimeEntry("F017", new DateOnly(2026, 12, 1), new TimeOnly(8, 0), new DateOnly(2026, 12, 1), new TimeOnly(16, 30), 8.5m, false, false, "Original"));
        entries[1].IsTravel.ShouldBeTrue();
        entries[1].Source.ShouldBe("New");
    }

    [Fact]
    public async Task An_open_stamp_has_no_exit()
    {
        await using var bc = BcTestHost.Start("time-entries");

        var entries = await Source(bc).GetTimeEntriesAsync("10042", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        var open = entries!.Single(e => e.EntryDate == new DateOnly(2026, 12, 2));
        open.ExitDate.ShouldBeNull(); // BC sends 0001-01-01 / 00:00:00
        open.ExitTime.ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_time_entry_id_the_personnel_number_is_the_stamp_id_and_a_night_shift_keeps_its_exit_date()
    {
        await using var bc = BcTestHost.Start("time-entries");

        var entries = await Source(bc).GetTimeEntriesAsync("10044", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), CancellationToken.None);

        var night = entries.ShouldHaveSingleItem();
        night.EntryDate.ShouldBe(new DateOnly(2026, 2, 27));
        night.ExitDate.ShouldBe(new DateOnly(2026, 2, 28));
        night.ExitTime.ShouldBe(new TimeOnly(6, 0));
        night.Source.ShouldBe("Modified");
    }

    [Fact]
    public async Task Unknown_personnel_number_is_null_and_no_stamps_are_asked_for()
    {
        await using var bc = BcTestHost.Start("time-entries");

        var entries = await Source(bc).GetTimeEntriesAsync("99999", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        entries.ShouldBeNull();
        bc.Server.LogEntries.Count(l => l.RequestMessage!.Path.EndsWith("/timeEntries", StringComparison.Ordinal)).ShouldBe(0);
    }

    [Fact]
    public async Task A_quote_in_the_personnel_number_cannot_leave_the_odata_string()
    {
        await using var bc = BcTestHost.Start("time-entries");

        await Source(bc).GetTimeEntriesAsync("1'0", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        bc.Server.LogEntries.Single().RequestMessage!.Query!["$filter"].Single().ShouldBe("no eq '1''0'");
    }

    [Fact]
    public async Task Requests_use_the_extension_paths_and_the_bc_token()
    {
        await using var bc = BcTestHost.Start("time-entries");

        await Source(bc).GetTimeEntriesAsync("10042", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        var requests = bc.Server.LogEntries.Select(l => l.RequestMessage!).ToList();
        requests.Select(r => r.Path).ShouldBe(
            ["/wghn/inventory/v1.0/companies(test-company)/staffEmployees", "/wghn/inventory/v1.0/companies(test-company)/timeEntries"]);
        requests.ShouldAllBe(r => r.Headers!["Authorization"].Single().StartsWith("Bearer token-", StringComparison.Ordinal));
    }
}
