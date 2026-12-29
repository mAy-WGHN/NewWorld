using Azure.Core;
using BcIntegration.Core.Errors;
using BcIntegration.Core.TimeRegistration;
using BcIntegration.Core.Vacation;
using BcIntegration.Infrastructure.BusinessCentral;
using Microsoft.Extensions.DependencyInjection;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>Stamping calls the codeunit <c>Zeiterfassung</c> like the HR tool, but without a PIN.</summary>
public sealed class BcTimeClockTests
{
    private static IBcTimeClock Clock(BcTestHost bc) => bc.Services.GetRequiredService<IBcTimeClock>();

    [Fact]
    public async Task The_day_combines_status_and_stamps()
    {
        await using var bc = BcTestHost.Start("time-clock");

        var (day, rejection) = await Clock(bc).GetDayAsync("10042", CancellationToken.None);

        rejection.ShouldBeNull();
        day!.ClockedIn.ShouldBeTrue();
        day.Travelling.ShouldBeFalse();
        day.WorkedToday.ShouldBeTrue();
        day.Entries.ShouldBe([new BcClockEntry("08:00", null, "Augsburg", false, true)]);
    }

    [Fact]
    public async Task A_stamp_sends_the_direction_and_no_pin()
    {
        await using var bc = BcTestHost.Start("time-clock");

        (await Clock(bc).StampAsync("10042", BcStampDirection.PauseStart, CancellationToken.None)).ShouldBeNull();

        var request = bc.Server.LogEntries.Single().RequestMessage!;
        request.Body!.ShouldContain("<direction>PauseStart</direction>");
        request.Body!.ShouldContain("<password></password>");
    }

    [Fact]
    public async Task With_an_own_soap_credential_only_soap_gets_its_token()
    {
        await using var bc = BcTestHost.Start(
            "time-clock",
            new Dictionary<string, string?> { ["Bc:SoapCredential"] = "Default", ["Bc:StoresPath"] = "test/stores" },
            services => services.AddKeyedSingleton<TokenCredential>(BcClientServiceCollectionExtensions.SoapCredentialKey, new SoapOnlyCredential()));

        await Clock(bc).StampAsync("10042", BcStampDirection.In, CancellationToken.None);
        await Should.ThrowAsync<Exception>(() => bc.Client.GetStoresModifiedSinceAsync(null, CancellationToken.None));

        var requests = bc.Server.LogEntries.Select(e => e.RequestMessage!).ToList();
        requests.Single(r => r.Method == "POST").Headers!["Authorization"].ToString().ShouldBe("Bearer soap-token");
        requests.First(r => r.Method == "GET").Headers!["Authorization"].ToString().ShouldStartWith("Bearer token-");
    }

    private sealed class SoapOnlyCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("soap-token", DateTimeOffset.MaxValue);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    [Fact]
    public async Task The_paid_month_comes_from_bc_as_it_is()
    {
        await using var bc = BcTestHost.Start("time-clock");
        var source = bc.Services.GetRequiredService<IBcPayMonthSource>();

        var (month, refusal) = await source.GetPayMonthAsync("10042", new DateOnly(2026, 12, 1), CancellationToken.None);

        refusal.ShouldBeNull();
        month!.To.ShouldBe(new DateOnly(2026, 12, 31));
        month.Days[0].ShouldBe(new BcPayDay(new DateOnly(2026, 12, 1), 7.5m, 1.25m, 0.5m, 0m, null, false, false, null));
        month.Days[1].AbsenceType.ShouldBe("URLAUB");
        bc.Server.LogEntries.Single().RequestMessage!.Body!.ShouldContain("<monthDate>2026-12-01</monthDate>");

        (await source.GetPayMonthAsync("10043", new DateOnly(2026, 12, 1), CancellationToken.None)).Refusal.ShouldBe(BcPayRefusal.NoSalaryPeriod);
    }

    [Fact]
    public async Task The_own_vacation_comes_from_bc_and_a_request_goes_there()
    {
        await using var bc = BcTestHost.Start("time-clock");
        var desk = bc.Services.GetRequiredService<IBcVacationDesk>();

        var (vacation, refusal) = await desk.GetOwnAsync("10042", CancellationToken.None);

        refusal.ShouldBeNull();
        vacation!.Balance.ShouldBe(new BcVacationBalance(30m, 2.5m, 0m, 12m, 5m, 15.5m));
        vacation.Requests[1].ShouldBe(new BcOwnVacationRequest(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 23), 3m, "requested", null));

        (await desk.RequestAsync("10042", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 3), CancellationToken.None)).ShouldBeNull();
        var sent = bc.Server.LogEntries.ToList()[^1].RequestMessage!.Body!;
        sent.ShouldContain("<startDate>2027-02-01</startDate>");
        sent.ShouldContain("<endDate>2027-02-03</endDate>");

        (await desk.RequestAsync("10043", new DateOnly(2027, 2, 6), new DateOnly(2027, 2, 7), CancellationToken.None)).ShouldBe(BcVacationRefusal.NoWorkdays);
    }

    [Theory]
    [InlineData("10043", BcClockRejection.NotPossible)]
    [InlineData("10044", BcClockRejection.NotAllowed)]
    [InlineData("10045", BcClockRejection.NoWorkLocation)]
    public async Task A_refusal_of_bc_is_a_code_without_its_text(string number, BcClockRejection expected)
    {
        await using var bc = BcTestHost.Start("time-clock");

        (await Clock(bc).StampAsync(number, BcStampDirection.In, CancellationToken.None)).ShouldBe(expected);
    }

    [Fact]
    public async Task Any_other_fault_is_an_outage_without_text_and_the_stamp_is_not_repeated()
    {
        await using var bc = BcTestHost.Start("time-clock");

        var ex = await Should.ThrowAsync<BcTransientFailureException>(() => Clock(bc).StampAsync("10046", BcStampDirection.In, CancellationToken.None));

        ex.ToString().ShouldNotContain("Erika");
        bc.Server.LogEntries.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_unknown_person_is_refused()
    {
        await using var bc = BcTestHost.Start("time-clock");

        var (day, rejection) = await Clock(bc).GetDayAsync("99999", CancellationToken.None);

        day.ShouldBeNull();
        rejection.ShouldBe(BcClockRejection.UnknownPerson);
    }

    [Fact]
    public async Task A_comment_is_added_or_refused_without_a_stamp_today()
    {
        await using var bc = BcTestHost.Start("time-clock");

        (await Clock(bc).CommentAsync("10042", "Stau <A8> & mehr", CancellationToken.None)).ShouldBeNull();
        (await Clock(bc).CommentAsync("10043", "x", CancellationToken.None)).ShouldBe(BcClockRejection.NotPossible);

        bc.Server.LogEntries[0].RequestMessage!.Body!.ShouldContain("<comment>Stau &lt;A8&gt; &amp; mehr</comment>");
    }
}
