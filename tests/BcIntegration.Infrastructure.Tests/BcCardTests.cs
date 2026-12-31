using BcIntegration.Contracts;
using BcIntegration.Core.Errors;
using BcIntegration.Core.MasterData;
using BcIntegration.Core.Roster;
using BcIntegration.Infrastructure.MasterData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace BcIntegration.Infrastructure.Tests;

/// <summary>Employee and cashier cards, lists and rosters of the extension: fetched once, kept, handed on only as DTOs.</summary>
public sealed class BcCardTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid Erika = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000042");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 22, 0, 0, TimeSpan.Zero));

    private BcTestHost Start(string cs, bool cards = true, string scenario = "cards") => BcTestHost.Start(
        scenario, new Dictionary<string, string?> { ["Bc:EmployeesFromCards"] = cards ? "true" : "false" }, s => s.AddSingleton<TimeProvider>(_time), cs);

    private static async Task<T> In<T>(BcTestHost bc, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = bc.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private static Task<MasterDataSyncResult> Sync(BcTestHost bc) => In(bc, s => s.GetRequiredService<MasterDataSynchronizer>().SyncAsync(CancellationToken.None));

    private static Task<BcPersonCard?> Card(BcTestHost bc, string number) => In(bc, s => s.GetRequiredService<BcCardReader>().GetAsync(number, CancellationToken.None));

    private static int Requests(BcTestHost bc, string entitySet) => bc.Server.LogEntries.Count(e => e.RequestMessage!.Path.EndsWith("/" + entitySet, StringComparison.Ordinal));

    private static void Answer(BcTestHost bc, string entitySet, string value) => bc.Server
        .Given(Request.Create().WithPath($"/wghn/inventory/v1.0/companies(test-company)/{entitySet}").UsingGet()).AtPriority(-1)
        .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json").WithBody($"{{\"value\":[{value}]}}"));

    private static string CardJson(Guid id, string no, string first, string last, string more = "") =>
        $$"""{"id":"{{id}}","no":"{{no}}","firstName":"{{first}}","lastName":"{{last}}","active":true,"workLocation":"MUS","employmentDate":"2024-01-01","exitDate":"0001-01-01"{{more}},"lastModifiedDateTime":"2026-12-31T21:59:00Z"}""";

    [Fact]
    public async Task The_first_run_keeps_the_cards_of_current_people_and_publishes_them_without_private_data()
    {
        var cs = await BcDatabase.CreateAsync(postgres);
        await using var bc = Start(cs);

        var result = await Sync(bc);

        result.EmployeesChanged.ShouldBe(2);
        await using var db = BcDatabase.Open(cs);
        (await db.BcRecords.Where(r => r.PersonnelNumber != null).Select(r => r.PersonnelNumber).Distinct().Order().ToListAsync()).ShouldBe(["10042", "10043"]);
        (await db.BcRecords.CountAsync(r => r.Kind == nameof(BcRecordKind.CashierCard))).ShouldBe(2);
        var outbox = await db.Set<OutboxMessage>().ToListAsync();
        var store = MessageJson.Deserialize<StoreChanged>(outbox.Single(m => m.MessageType == "StoreChanged").Payload);
        var people = outbox.Where(m => m.MessageType == "EmployeeChanged").ToList();
        people.Select(m => MessageJson.Deserialize<EmployeeChanged>(m.Payload)).ShouldAllBe(m => m.HomeStoreId == store.StoreId); // the main link wins over the location of the card
        people.ShouldAllBe(m => !m.Payload.Contains("Hauptstra") && !m.Payload.Contains("1990") && !m.Payload.Contains("example.org"));
        outbox.ShouldNotContain(m => m.MessageType == "EmployeeHired");
    }

    [Fact]
    public async Task The_card_is_composed_from_the_kept_records()
    {
        await using var bc = Start(await BcDatabase.CreateAsync(postgres));
        await Sync(bc);
        var requests = bc.RequestCount("GET");

        var card = (await Card(bc, "10042"))!;

        card.MainWorkLocation.ShouldBe(new BcCodeName("MUS", "Musterstadt"));
        card.OtherWorkLocations.ShouldBe([new BcCodeName("HO", "Head Office")]);
        card.Region.ShouldBe(new BcCodeName("SUED", "Region Süd"));
        card.WorkRole.ShouldBe(new BcCodeName("VERKAUF", "Verkauf"));
        card.SupervisorName.ShouldBe("Max Filialleiter");
        card.ExitDate.ShouldBeNull();
        card.Private.ShouldBe(new BcPrivateData("Weiblich", new DateOnly(1990, 2, 28), "Hauptstraße 1, Hinterhaus", "12345", "Musterstadt", null, "0170 1", "erika@example.org"));
        card.Cashier!.ReceiptName.ShouldBe("Erika");
        card.Cashier.Stores.ShouldBe([new BcCashierStore("F017", "Filiale Musterstadt", null)]);
        (await Card(bc, "10043"))!.Cashier!.Blocked.ShouldBeTrue(); // found by the personnel number, the link is empty
        (await Card(bc, "10043"))!.Private.Gender.ShouldBeNull();
        (await Card(bc, "10060")).ShouldBeNull();
        bc.RequestCount("GET").ShouldBe(requests);
    }

    [Fact]
    public async Task Later_runs_ask_only_for_changed_cards_and_once_a_day_for_everything()
    {
        await using var bc = Start(await BcDatabase.CreateAsync(postgres));
        await Sync(bc);
        _time.Advance(TimeSpan.FromMinutes(15));
        Answer(bc, "employeeCards", "");

        (await Sync(bc)).EmployeesChanged.ShouldBe(0);
        Requests(bc, "employeeCards").ShouldBe(2);
        Requests(bc, "workRegions").ShouldBe(1);
        (await Card(bc, "10042")).ShouldNotBeNull();

        Answer(bc, "employeeCards", CardJson(Erika, "10042", "Erika", "Mustermann"));
        Answer(bc, "workRegions", "");
        _time.Advance(TimeSpan.FromDays(1));
        await Sync(bc);
        Requests(bc, "workRegions").ShouldBe(2);
        (await Card(bc, "10043")).ShouldBeNull(); // deleted in BC
        (await Card(bc, "10042"))!.Region.ShouldBe(new BcCodeName("SUED", null));
    }

    [Fact]
    public async Task A_new_person_brings_the_cashier_card_at_once_and_counts_as_hired()
    {
        var cs = await BcDatabase.CreateAsync(postgres);
        await using var bc = Start(cs);
        await Sync(bc);
        _time.Advance(TimeSpan.FromMinutes(15));
        Answer(bc, "employeeCards", string.Join(',', CardJson(Erika, "10042", "Erika", "Mustermann"), CardJson(Guid.NewGuid(), "10070", "Neu", "Hier")));
        Answer(bc, "cashierCards", """{"id":"66666666-0000-0000-0000-000000000070","staffId":"10070","nameOnReceipt":"Neu","lastModifiedDateTime":"2026-12-31T21:59:00Z"}""");

        (await Sync(bc)).Hired.ShouldBe(1);

        (await Card(bc, "10070"))!.Cashier!.ReceiptName.ShouldBe("Neu");
    }

    [Fact]
    public async Task No_cards_at_all_is_a_failure_and_deletes_nothing()
    {
        await using var bc = Start(await BcDatabase.CreateAsync(postgres));
        await Sync(bc);
        _time.Advance(TimeSpan.FromDays(2));
        Answer(bc, "employeeCards", "");

        (await Should.ThrowAsync<BcTechnicalFailureException>(() => Sync(bc))).Reason.ShouldBe("BcNoEmployeeCards");

        (await Card(bc, "10042")).ShouldNotBeNull();
    }

    [Fact]
    public async Task A_known_person_keeps_the_internal_id_under_a_new_record_but_somebody_else_with_the_number_is_skipped()
    {
        var cs = await BcDatabase.CreateAsync(postgres);
        await using (var before = Start(cs, cards: false, scenario: "master-data"))
        {
            await Sync(before);
        }

        Guid internalId;
        string name;
        await using (var db = BcDatabase.Open(cs))
        {
            var erika = await db.EmployeeStates.SingleAsync(e => e.PersonnelNumber == "10042");
            (internalId, name) = (erika.EmployeeId, erika.Name);
        }

        var parts = name.Split(' ', 2);
        await using var bc = Start(cs);
        Answer(bc, "employeeCards", string.Join(',', CardJson(Guid.NewGuid(), "10042", parts[0], parts[1]), CardJson(Guid.NewGuid(), "10043", "Ganz", "Anders", ",\"city\":\"Geheim\"")));

        var result = await Sync(bc);

        result.Conflicts.ShouldBe(1);
        await using var after = BcDatabase.Open(cs);
        (await after.EmployeeStates.SingleAsync(e => e.PersonnelNumber == "10042")).EmployeeId.ShouldBe(internalId);
        (await after.IdMappings.CountAsync(m => m.InternalId == internalId)).ShouldBe(1);
        (await after.EmployeeStates.SingleAsync(e => e.PersonnelNumber == "10043")).Name.ShouldNotBe("Ganz Anders");
        (await Card(bc, "10043")).ShouldBeNull();
    }

    [Fact]
    public async Task The_cards_of_the_demo_landscape_give_the_same_people_as_the_former_employee_page()
    {
        async Task<List<string>> PeopleOf(bool cards)
        {
            var cs = await BcDatabase.CreateAsync(postgres);
            await using var bc = Start(cs, cards, "e2e-landscape");
            (await Sync(bc)).Conflicts.ShouldBe(0);
            await using var db = BcDatabase.Open(cs);
            var stores = await db.StoreStates.ToDictionaryAsync(s => s.StoreId, s => s.StoreNumber);
            return [.. (await db.EmployeeStates.OrderBy(e => e.PersonnelNumber).ToListAsync()).Select(e => $"{e.PersonnelNumber} {e.Name} {(e.HomeStoreId is { } id ? stores[id] : "-")}")];
        }

        var people = await PeopleOf(cards: true);
        people.Count.ShouldBeGreaterThan(5);
        people.ShouldBe(await PeopleOf(cards: false));
    }

    [Fact]
    public async Task Erasure_deletes_all_records_of_the_person_and_they_do_not_come_back()
    {
        var cs = await BcDatabase.CreateAsync(postgres);
        await using var bc = Start(cs);
        await Sync(bc);
        await using var db = BcDatabase.Open(cs);
        var id = await db.EmployeeStates.Where(e => e.PersonnelNumber == "10042").Select(e => e.EmployeeId).SingleAsync();

        (await In(bc, s => s.GetRequiredService<EmployeeErasure>().RequestAsync(id, CancellationToken.None))).ShouldBeTrue();
        (await db.BcRecords.CountAsync(r => r.PersonnelNumber == "10042")).ShouldBe(0);

        _time.Advance(TimeSpan.FromDays(2));
        await Sync(bc);
        (await db.BcRecords.Where(r => r.PersonnelNumber != null).ToListAsync()).ShouldAllBe(r => !r.Data.Contains("Mustermann"));
    }

    [Fact]
    public async Task The_roster_shows_released_shifts_and_absences_without_a_reason()
    {
        await using var bc = Start(await BcDatabase.CreateAsync(postgres));
        await Sync(bc);

        var roster = (await In(bc, s => s.GetRequiredService<BcRosterReader>().GetAsync("F017", new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10), CancellationToken.None)))!;

        roster.ShouldBe(
        [
            new RosterEntry("10042", "Erika Mustermann", new DateOnly(2027, 1, 4), false, new TimeOnly(8, 0), new TimeOnly(16, 30), false, 8, "Verkauf", "MUS", "Musterstadt"),
            new RosterEntry("10043", "Max Filialleiter", new DateOnly(2027, 1, 4), false, new TimeOnly(18, 0), new TimeOnly(2, 0), true, 8, "Filialleitung", "MUS", "Musterstadt"),
            new RosterEntry("10043", "Max Filialleiter", new DateOnly(2027, 1, 5), true, null, null, false, 0, null, null),
        ]);
        bc.Server.LogEntries[^1].RequestMessage!.Query!["$filter"].ToString()
            .ShouldBe("(workLocation eq 'MUS') and scheduleDate ge 2027-01-04 and scheduleDate le 2027-01-10");
        // A mixed roster asks for people instead of a store.
        var mixed = await In(bc, s => s.GetRequiredService<BcRosterReader>().GetForPeopleAsync(["10042", "10043"], new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10), CancellationToken.None));
        mixed.ShouldBe(roster);
        bc.Server.LogEntries[^1].RequestMessage!.Query!["$filter"].ToString()
            .ShouldBe("(employeeNo eq '10042' or employeeNo eq '10043') and scheduleDate ge 2027-01-04 and scheduleDate le 2027-01-10");
        (await In(bc, s => s.GetRequiredService<BcRosterReader>().GetAsync("F099", new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10), CancellationToken.None))).ShouldBeNull();
    }
}
