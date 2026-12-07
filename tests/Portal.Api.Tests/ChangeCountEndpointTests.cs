using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.ChangeCounts;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The daily count of the change money (decision 58). Erika counts for store A, Ben for store B (both <c>changecount:submit</c> for their store only),
/// Rita is the revision (<c>changecount:read</c> everywhere and <c>changecount:receive-alerts</c>), Ingo leads the district of store B (no privileges), Hanna is the administration.
/// The clock is Friday 2026-10-23, 12:00 UTC.
/// </summary>
public sealed class ChangeCountEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid District = Guid.Parse("00000000-0000-0000-0000-0000000d1700");
    private static readonly string[] Keys = ["200", "100", "50", "20", "10", "5", "2", "1"];

    private readonly Dictionary<Guid, Guid> registers = [];

    /// <summary>The register created for the store in <c>StartedAsync</c> (stores A and B); an unknown id for any other.</summary>
    private Guid Reg(Guid? store) => store is { } s && registers.TryGetValue(s, out var id) ? id : Guid.NewGuid();

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        registers[StoreA] = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");
        registers[StoreB] = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreB, "Kasse 1");
        var structure = new
        {
            districts = new object[] { new { id = District, name = "Süd", leaderIds = new[] { It } } },
            regions = Array.Empty<object>(),
            stores = new object[] { new { storeId = StoreB, districtId = District, regionId = (Guid?)null } },
        };
        using var response = await api.SendAsync(HttpMethod.Put, "/api/logbook/structure", Hanna, structure);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        api.Grant(Erika, new TestGrant(PortalPrivileges.ChangeCountSubmit, StoreIds: [StoreA]));
        api.Grant(Ben, new TestGrant(PortalPrivileges.ChangeCountSubmit, StoreIds: [StoreB]));
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ChangeCountRead), TestGrant.Everywhere(PortalPrivileges.ChangeCountReceiveAlerts));
        return api;
    }

    private object Body(Guid? store, int rolls = 5, decimal other = 120.50m, Action<Dictionary<string, int?>>? change = null, Guid? register = null)
    {
        var map = Keys.ToDictionary(k => k, _ => (int?)rolls);
        change?.Invoke(map);
        return new { storeId = store, registerId = register ?? Reg(store), rolls = map, otherAmount = other };
    }

    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body, HttpStatusCode expected)
    {
        using var response = await api.SendAsync(method, url, person, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return response.IsSuccessStatusCode ? await DataAsync(response) : default;
    }

    private Task<JsonElement> CountAsync(PortalApi api, Guid person, Guid store, int rolls = 5, decimal other = 120.50m, Action<Dictionary<string, int?>>? change = null, Guid? register = null) =>
        SendAsync(api, HttpMethod.Post, "/api/change-counts", person, Body(store, rolls, other, change, register), HttpStatusCode.Created);

    private static void NextDay(PortalApi api) => api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromDays(1));

    private static async Task<List<SendNotification>> AlertsAsync(PortalApi api) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey.StartsWith("portal.change-count-difference.", StringComparison.Ordinal))];

    // ------------------------------------------------------------------ counting

    [Fact]
    public async Task The_form_lists_the_stores_of_the_person_with_todays_state_and_never_the_values()
    {
        var api = await StartedAsync();

        var before = await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK);
        before.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([StoreA]);
        before.GetProperty("stores")[0].GetProperty("countedToday").GetBoolean().ShouldBeFalse();

        await CountAsync(api, Erika, StoreA);

        var after = await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK);
        after.GetProperty("stores")[0].GetProperty("countedToday").GetBoolean().ShouldBeTrue();
        after.GetRawText().ShouldNotContain("rolls");
        after.GetRawText().ShouldNotContain("120");
    }

    [Fact]
    public async Task Counting_needs_the_privilege_for_the_store()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/change-counts", null, Body(StoreA), HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Revisor, Body(StoreA), HttpStatusCode.Forbidden); // reads, may not count
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreB), HttpStatusCode.Forbidden); // another store
        await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Revisor, null, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_form_with_a_missing_or_wrong_value_is_refused_and_nothing_is_stored()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(null), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreA, change: m => m.Remove("50")), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreA, change: m => m["20"] = -1), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreA, other: 1.234m), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, new { storeId = StoreA, registerId = Reg(StoreA), rolls = (object?)null, otherAmount = (decimal?)null }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(Guid.NewGuid()), HttpStatusCode.Forbidden); // not in reach: not even said whether it exists

        using var scope = api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().ChangeCounts.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_closed_store_cannot_be_counted_for()
    {
        var api = await StartedAsync();
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmit));

        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreD), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(Guid.NewGuid()), HttpStatusCode.Forbidden); // unknown: not in the stores of the person
    }

    [Fact]
    public async Task The_answer_does_not_say_whether_the_count_differs_and_a_second_count_on_the_day_is_a_correction()
    {
        var api = await StartedAsync();
        await CountAsync(api, Erika, StoreA);
        NextDay(api);

        var first = await CountAsync(api, Erika, StoreA, rolls: 9); // differs from yesterday
        first.GetProperty("correction").GetBoolean().ShouldBeFalse();
        first.GetRawText().ShouldNotContain("ifference");

        var second = await CountAsync(api, Erika, StoreA, rolls: 5);
        second.GetProperty("correction").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Every_employee_with_the_own_privilege_counts_for_the_own_main_store_only()
    {
        var api = await StartedAsync();
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmitOwn)); // main store A
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmitOwn)); // main store B

        var form = await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK);
        form.GetProperty("stores").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ShouldBe([StoreA]);

        await CountAsync(api, Erika, StoreA);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreB), HttpStatusCode.Forbidden); // not the own store
        (await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Ben, null, HttpStatusCode.OK)).GetProperty("stores")[0].GetProperty("id").GetGuid().ShouldBe(StoreB);
    }

    [Fact]
    public async Task The_own_store_comes_on_top_of_the_stores_of_the_scoped_privilege_and_counts_once()
    {
        var api = await StartedAsync();
        api.Grant(Erika, new TestGrant(PortalPrivileges.ChangeCountSubmit, StoreIds: [StoreB, StoreA]), TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmitOwn));

        var form = await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK);

        form.GetProperty("stores").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ShouldBe([StoreA, StoreB]);
    }

    [Fact]
    public async Task A_person_without_a_main_store_gets_no_store_from_the_own_privilege()
    {
        var api = await StartedAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            await db.People.Where(p => p.EmployeeId == Erika).ExecuteUpdateAsync(p => p.SetProperty(x => x.HomeStoreId, (Guid?)null));
        }

        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmitOwn));

        (await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK)).GetProperty("stores").GetArrayLength().ShouldBe(0);
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreA), HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ differences and who is told

    [Fact]
    public async Task The_first_count_and_an_unchanged_count_tell_nobody()
    {
        var api = await StartedAsync();

        await CountAsync(api, Ben, StoreB);
        NextDay(api);
        await CountAsync(api, Ben, StoreB); // the same as yesterday

        (await AlertsAsync(api)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_difference_tells_the_district_leader_and_the_revision_once_each_and_not_the_person_who_counted()
    {
        var api = await StartedAsync();
        api.Grant(Hanna, TestGrant.Everywhere(PortalPrivileges.ChangeCountReceiveAlerts)); // a second person of the audit group
        await CountAsync(api, Ben, StoreB);
        NextDay(api);

        await CountAsync(api, Ben, StoreB, change: m => m["20"] = 4); // someone miscounted

        var alerts = await AlertsAsync(api);
        alerts.Count.ShouldBe(2);
        var district = alerts.Single(n => n.TemplateKey == ChangeCountNotifier.District);
        district.RecipientEmployeeIds.ShouldBe([It]); // the district leader is told whatever the privileges
        var audit = alerts.Single(n => n.TemplateKey == ChangeCountNotifier.Audit);
        audit.RecipientEmployeeIds.ShouldBe([Hanna, Revisor], ignoreOrder: true);
        audit.Data["store"].ShouldBe("018 Store B – Kasse 1"); // store and register
        audit.Data.Keys.ShouldBe(["store"]); // the message names the store, never the values
        audit.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push], ignoreOrder: true);
        audit.DeepLink.ShouldBe("/change-counts");
    }

    [Fact]
    public async Task A_district_leader_who_is_also_in_the_audit_group_gets_one_message()
    {
        var api = await StartedAsync();
        api.Grant(It, TestGrant.Everywhere(PortalPrivileges.ChangeCountReceiveAlerts));
        await CountAsync(api, Ben, StoreB);
        NextDay(api);

        await CountAsync(api, Ben, StoreB, other: 99m);

        var alerts = await AlertsAsync(api);
        alerts.SelectMany(n => n.RecipientEmployeeIds).Count(p => p == It).ShouldBe(1);
        alerts.Single(n => n.TemplateKey == ChangeCountNotifier.Audit).RecipientEmployeeIds.ShouldBe([Hanna, Revisor], ignoreOrder: true); // Hanna (administration) holds every privilege
    }

    [Fact]
    public async Task A_store_without_a_district_tells_only_the_audit_group()
    {
        var api = await StartedAsync();
        await CountAsync(api, Erika, StoreA); // store A is in no district
        NextDay(api);

        await CountAsync(api, Erika, StoreA, rolls: 1);

        (await AlertsAsync(api)).Single().TemplateKey.ShouldBe(ChangeCountNotifier.Audit);
    }

    // ------------------------------------------------------------------ reading

    [Fact]
    public async Task The_history_shows_the_values_and_what_differed_from_the_count_before()
    {
        var api = await StartedAsync();
        await CountAsync(api, Ben, StoreB);
        NextDay(api);
        await CountAsync(api, Ben, StoreB, other: 100m, change: m => m["200"] = 3);

        var list = await SendAsync(api, HttpMethod.Get, "/api/change-counts", Revisor, null, HttpStatusCode.OK);

        var items = list.GetProperty("items").EnumerateArray().ToList();
        items.Count.ShouldBe(2);
        var newest = items[0];
        newest.GetProperty("day").GetString().ShouldBe("2026-10-24");
        newest.GetProperty("countedBy").GetString().ShouldBe("Ben Beispiel");
        newest.GetProperty("rolls").GetProperty("200").GetInt32().ShouldBe(3);
        newest.GetProperty("otherAmount").GetDecimal().ShouldBe(100m);
        newest.GetProperty("hasDifference").GetBoolean().ShouldBeTrue();
        newest.GetProperty("differences").EnumerateArray().Select(d => (d.GetProperty("key").GetString(), d.GetProperty("label").GetString(), d.GetProperty("previous").GetDecimal(), d.GetProperty("current").GetDecimal()))
            .ShouldBe([("200", "2 €", 5m, 3m), ("other", "Sonstiges Bargeld (Wechselgeldbehälter)", 120.50m, 100m)]);
        items[1].GetProperty("hasDifference").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_correction_is_kept_and_the_older_count_of_the_day_is_marked_as_replaced()
    {
        var api = await StartedAsync();
        await CountAsync(api, Ben, StoreB);
        NextDay(api);
        await CountAsync(api, Ben, StoreB, rolls: 9); // miscounted
        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromMinutes(5));
        await CountAsync(api, Ben, StoreB, rolls: 5); // counted again

        var items = (await SendAsync(api, HttpMethod.Get, "/api/change-counts", Revisor, null, HttpStatusCode.OK)).GetProperty("items").EnumerateArray().ToList();

        items.Select(i => i.GetProperty("superseded").GetBoolean()).ShouldBe([false, true, false]);
        items[0].GetProperty("hasDifference").GetBoolean().ShouldBeFalse(); // the correction matches the day before
    }

    [Fact]
    public async Task The_history_is_for_those_who_may_read_and_for_the_district_leader_of_the_store_and_stays_within_their_stores()
    {
        var api = await StartedAsync();
        await CountAsync(api, Erika, StoreA);
        await CountAsync(api, Ben, StoreB);

        await SendAsync(api, HttpMethod.Get, "/api/change-counts", null, null, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Get, "/api/change-counts", Erika, null, HttpStatusCode.Forbidden); // counts, but must not look at it

        var all = await SendAsync(api, HttpMethod.Get, "/api/change-counts", Revisor, null, HttpStatusCode.OK);
        all.GetProperty("items").GetArrayLength().ShouldBe(2);

        var district = await SendAsync(api, HttpMethod.Get, "/api/change-counts", It, null, HttpStatusCode.OK); // leads the district of store B, no privilege
        district.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("storeId").GetGuid()).ShouldBe([StoreB]);
        await SendAsync(api, HttpMethod.Get, $"/api/change-counts?storeId={StoreA}", It, null, HttpStatusCode.Forbidden);

        api.Grant(Ben, new TestGrant(PortalPrivileges.ChangeCountRead, StoreIds: [StoreA]));
        (await SendAsync(api, HttpMethod.Get, "/api/change-counts", Ben, null, HttpStatusCode.OK)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("storeId").GetGuid()).ShouldBe([StoreA]);
    }

    [Fact]
    public async Task The_list_says_which_stores_have_not_counted_today_and_filters_by_date()
    {
        var api = await StartedAsync();
        await CountAsync(api, Ben, StoreB);
        NextDay(api);

        var list = await SendAsync(api, HttpMethod.Get, "/api/change-counts", Revisor, null, HttpStatusCode.OK);
        var stores = list.GetProperty("stores").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetGuid());
        stores[StoreB].GetProperty("countedToday").GetBoolean().ShouldBeFalse();
        stores[StoreB].GetProperty("lastDay").GetString().ShouldBe("2026-10-23");
        stores.ContainsKey(StoreD).ShouldBeFalse(); // closed

        (await SendAsync(api, HttpMethod.Get, "/api/change-counts?from=2026-10-24", Revisor, null, HttpStatusCode.OK)).GetProperty("items").GetArrayLength().ShouldBe(0);
        (await SendAsync(api, HttpMethod.Get, "/api/change-counts?from=2026-10-23&to=2026-10-23", Revisor, null, HttpStatusCode.OK)).GetProperty("items").GetArrayLength().ShouldBe(1);
    }

    // ------------------------------------------------------------------ keeping and deleting

    [Fact]
    public async Task Counts_older_than_the_retention_are_deleted_when_a_new_one_comes_in()
    {
        var api = await StartedAsync();
        await CountAsync(api, Ben, StoreB);
        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromDays(400));

        await CountAsync(api, Ben, StoreB);

        using var scope = api.Services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<PortalDbContext>().ChangeCounts.AsNoTracking().ToListAsync();
        rows.Count.ShouldBe(1);
        rows[0].PreviousId.ShouldNotBeNull(); // it was compared with the old count before that was deleted
    }

    // ------------------------------------------------------------------ per cash register (decision 66)

    [Fact]
    public async Task Every_register_of_a_store_is_compared_with_its_own_earlier_count_and_corrected_on_its_own()
    {
        var api = await StartedAsync();
        var second = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");
        await CountAsync(api, Erika, StoreA, rolls: 5); // register 1
        await CountAsync(api, Erika, StoreA, rolls: 9, register: second); // register 2: its own first count, not a correction of register 1
        NextDay(api);

        var again = await CountAsync(api, Erika, StoreA, rolls: 5, register: Reg(StoreA)); // as yesterday on register 1: no difference
        again.GetProperty("correction").GetBoolean().ShouldBeFalse();
        (await AlertsAsync(api)).ShouldBeEmpty();

        var other = await CountAsync(api, Erika, StoreA, rolls: 5, register: second); // register 2 had 9 yesterday: a difference, although register 1 matches
        other.GetProperty("correction").GetBoolean().ShouldBeFalse();
        var alerts = await AlertsAsync(api);
        alerts.Count.ShouldBe(1);
        alerts[0].Data["store"].ShouldBe("017 Store A – Kasse 2"); // the message names the register

        var correction = await CountAsync(api, Erika, StoreA, rolls: 9, register: second);
        correction.GetProperty("correction").GetBoolean().ShouldBeTrue(); // the second count of register 2 on the day
        var list = await SendAsync(api, HttpMethod.Get, $"/api/change-counts?storeId={StoreA}", Revisor, null, HttpStatusCode.OK);
        list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("registerName").GetString()).ToHashSet().ShouldBe(["Kasse 1", "Kasse 2"], ignoreOrder: true);
        list.GetProperty("items").EnumerateArray().First().GetProperty("registerId").GetGuid().ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task The_store_counts_as_counted_today_only_when_every_active_register_was_counted()
    {
        var api = await StartedAsync();
        var second = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");

        async Task<JsonElement> StoreAsync() =>
            (await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK)).GetProperty("stores").EnumerateArray().Single();

        (await StoreAsync()).GetProperty("countedToday").GetBoolean().ShouldBeFalse();
        await CountAsync(api, Erika, StoreA);
        var half = await StoreAsync();
        half.GetProperty("countedToday").GetBoolean().ShouldBeFalse();
        half.GetProperty("registers").EnumerateArray().Select(x => (x.GetProperty("name").GetString(), x.GetProperty("countedToday").GetBoolean()))
            .ShouldBe([("Kasse 1", true), ("Kasse 2", false)]);

        await CountAsync(api, Erika, StoreA, register: second);
        (await StoreAsync()).GetProperty("countedToday").GetBoolean().ShouldBeTrue();

        // a deactivated register does not have to be counted any more
        var third = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 3");
        (await StoreAsync()).GetProperty("countedToday").GetBoolean().ShouldBeFalse();
        (await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, third, new { active = false })).Dispose();
        (await StoreAsync()).GetProperty("countedToday").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_missing_foreign_deactivated_or_key_box_register_is_refused_with_422_on_registerId()
    {
        var api = await StartedAsync();
        var keyBox = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Schlüssel", "keybox");
        var deactivated = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Alt");
        (await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, deactivated, new { active = false })).Dispose();

        async Task RefuseAsync(object body)
        {
            using var response = await api.SendAsync(HttpMethod.Post, "/api/change-counts", Erika, body);
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, await response.Content.ReadAsStringAsync());
            (await ErrorAsync(response)).GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldContain("registerId");
        }

        await RefuseAsync(Body(StoreA, register: keyBox));
        await RefuseAsync(Body(StoreA, register: Reg(StoreB))); // a register of another store
        await RefuseAsync(Body(StoreA, register: deactivated));
        await RefuseAsync(Body(StoreA, register: Guid.NewGuid()));
        await RefuseAsync(new { storeId = StoreA, rolls = Keys.ToDictionary(k => k, _ => 5), otherAmount = 1m }); // no registerId at all

        using var scope = api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().ChangeCounts.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_store_without_registers_cannot_be_counted_and_is_never_counted_today()
    {
        var api = await StartedAsync();
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmit));

        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, Body(StoreC, register: Guid.NewGuid()), HttpStatusCode.UnprocessableEntity);

        var form = await SendAsync(api, HttpMethod.Get, "/api/change-counts/form", Erika, null, HttpStatusCode.OK);
        var store = form.GetProperty("stores").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == StoreC);
        store.GetProperty("countedToday").GetBoolean().ShouldBeFalse();
        store.GetProperty("registers").GetArrayLength().ShouldBe(0);
    }
}
