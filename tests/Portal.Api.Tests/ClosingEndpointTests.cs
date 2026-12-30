using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Portal.Core;
using Portal.Infrastructure;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The closing wizard (docs/ladenschluss.md). Erika (main store A) and Ben (main store B) may carry out a closing (<c>closing:run-own</c>, for any store for now);
/// Ingo (IT, Head Office) maintains the modules (<c>closing:manage-modules</c>); Rita has neither. The clock is Friday 2026-10-23, 12:00 UTC.
/// </summary>
public sealed class ClosingEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Keys = ["200", "100", "50", "20", "10", "5", "2", "1"];

    private Guid registerA;

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        registerA = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1"); // decision 66: the money count is counted per register, the change money per store (decision 69)
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ClosingRunOwn));
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.ClosingRunOwn));
        api.Grant(It, TestGrant.Everywhere(PortalPrivileges.ClosingManageModules));
        return api;
    }

    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body, HttpStatusCode expected)
    {
        using var response = await api.SendAsync(method, url, person, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NoContent ? await DataAsync(response) : default;
    }

    private static object Checklist(string name, params string[] points) =>
        new { name, kind = "Checklist", items = points.Select(p => new { title = p, hint = (string?)null }).ToArray() };

    private static object CountModule(string name = "Wechselgeld") => new { name, kind = "Embedded", embeddedKey = "change-count" };

    private static async Task<Guid> CreateModuleAsync(PortalApi api, object module, params Guid[] stores)
    {
        var created = await SendAsync(api, HttpMethod.Post, "/api/closing/modules", It, module, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        if (stores.Length > 0)
        {
            await SendAsync(api, HttpMethod.Put, $"/api/closing/modules/{id}/stores", It, new { storeIds = stores }, HttpStatusCode.OK);
        }

        return id;
    }

    private static Task<JsonElement> StartRunAsync(PortalApi api, Guid person, Guid store, HttpStatusCode expected = HttpStatusCode.OK) =>
        SendAsync(api, HttpMethod.Post, $"/api/closing/stores/{store}/run", person, null, expected);

    private static IEnumerable<Guid> ItemIds(JsonElement run) =>
        run.GetProperty("modules").EnumerateArray().SelectMany(m => m.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("id").GetGuid());

    private static object Count(int rolls = 5, decimal other = 120.50m) => new { rolls = Keys.ToDictionary(k => k, _ => rolls), otherAmount = other };

    // ------------------------------------------------------------------ rights

    [Fact]
    public async Task Carrying_out_needs_the_privilege_to_run_and_maintaining_the_privilege_to_manage()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Get, "/api/closing/stores", null, null, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Get, "/api/closing/stores", Revisor, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/stores/{StoreA}/run", Revisor, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/closing/stores", Erika, null, HttpStatusCode.OK);

        await SendAsync(api, HttpMethod.Get, "/api/closing/modules", Erika, null, HttpStatusCode.Forbidden); // may run, may not maintain
        await SendAsync(api, HttpMethod.Post, "/api/closing/modules", Erika, Checklist("Kaffee", "Reinigen"), HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/closing/embedded-types", Revisor, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/closing/modules", It, null, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Get, "/api/closing/runs/" + Guid.NewGuid(), Revisor, null, HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ maintaining

    [Fact]
    public async Task A_checklist_and_an_embedded_module_are_created_changed_ordered_and_deleted()
    {
        var api = await StartedAsync();
        var coffee = await CreateModuleAsync(api, Checklist("Kaffeemaschine", "Reinigen", "Bohnen auffüllen"));
        var cash = await CreateModuleAsync(api, CountModule());

        var list = await SendAsync(api, HttpMethod.Get, "/api/closing/modules", It, null, HttpStatusCode.OK);
        list.EnumerateArray().Select(m => m.GetProperty("name").GetString()).ShouldBe(["Kaffeemaschine", "Wechselgeld"]);
        list[1].GetProperty("embeddedLabel").GetString().ShouldBe("Wechselgeld zählen");

        var changed = await SendAsync(api, HttpMethod.Put, $"/api/closing/modules/{coffee}", It,
            new { name = "Kaffeemaschine", kind = "Checklist", items = new[] { new { id = (Guid?)null, title = "Reinigen", hint = "Siehe Aushang" } } }, HttpStatusCode.OK);
        changed.GetProperty("items").GetArrayLength().ShouldBe(1);
        changed.GetProperty("items")[0].GetProperty("hint").GetString().ShouldBe("Siehe Aushang");

        var ordered = await SendAsync(api, HttpMethod.Put, "/api/closing/modules/order", It, new { moduleIds = new[] { cash, coffee } }, HttpStatusCode.OK);
        ordered.EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ShouldBe([cash, coffee]);
        await SendAsync(api, HttpMethod.Put, "/api/closing/modules/order", It, new { moduleIds = new[] { cash } }, HttpStatusCode.UnprocessableEntity);

        await SendAsync(api, HttpMethod.Delete, $"/api/closing/modules/{cash}", It, null, HttpStatusCode.NoContent);
        await SendAsync(api, HttpMethod.Delete, $"/api/closing/modules/{cash}", It, null, HttpStatusCode.NotFound);
        (await SendAsync(api, HttpMethod.Get, "/api/closing/modules", It, null, HttpStatusCode.OK)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_module_with_wrong_content_is_refused()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/closing/modules", It, Checklist(" ", "Reinigen"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/closing/modules", It, Checklist("Kaffee"), HttpStatusCode.UnprocessableEntity); // no point
        await SendAsync(api, HttpMethod.Post, "/api/closing/modules", It, Checklist("Kaffee", " "), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/closing/modules", It, new { name = "X", kind = "Embedded", embeddedKey = "unknown" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/closing/modules", It, new { name = "X", kind = "Other" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/closing/modules/{Guid.NewGuid()}", It, Checklist("Kaffee", "Reinigen"), HttpStatusCode.NotFound);
        (await SendAsync(api, HttpMethod.Get, "/api/closing/modules", It, null, HttpStatusCode.OK)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_module_is_shown_only_for_the_stores_it_is_set_for()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Kaffeemaschine", "Reinigen"), StoreA);

        var stores = await SendAsync(api, HttpMethod.Get, "/api/closing/stores", Erika, null, HttpStatusCode.OK);
        stores.GetProperty("homeStoreId").GetGuid().ShouldBe(StoreA);
        var byId = stores.GetProperty("stores").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetGuid(), s => s.GetProperty("hasModules").GetBoolean());
        byId[StoreA].ShouldBeTrue();
        byId[StoreB].ShouldBeFalse();
        byId.ContainsKey(StoreD).ShouldBeFalse(); // closed

        var module = (await SendAsync(api, HttpMethod.Get, "/api/closing/modules", It, null, HttpStatusCode.OK))[0];
        module.GetProperty("storeIds").EnumerateArray().Select(s => s.GetGuid()).ShouldBe([StoreA]);

        await SendAsync(api, HttpMethod.Put, $"/api/closing/modules/{module.GetProperty("id").GetGuid()}/stores", It, new { storeIds = new[] { Guid.NewGuid() } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/closing/modules/{module.GetProperty("id").GetGuid()}/stores", It, new { storeIds = Array.Empty<Guid>() }, HttpStatusCode.OK);
        (await SendAsync(api, HttpMethod.Get, "/api/closing/stores", Erika, null, HttpStatusCode.OK)).GetProperty("stores").EnumerateArray().ShouldAllBe(s => !s.GetProperty("hasModules").GetBoolean());
    }

    // ------------------------------------------------------------------ carrying out

    [Fact]
    public async Task A_store_without_modules_cannot_start_a_closing_and_a_closed_or_unknown_store_neither()
    {
        var api = await StartedAsync();

        await StartRunAsync(api, Erika, StoreA, HttpStatusCode.Conflict);
        await StartRunAsync(api, Erika, StoreD, HttpStatusCode.UnprocessableEntity);
        await StartRunAsync(api, Erika, Guid.NewGuid(), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Everything_shown_is_mandatory_and_the_closing_completes_only_when_all_is_done()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Kaffeemaschine", "Reinigen", "Bohnen auffüllen"), StoreA);
        await CreateModuleAsync(api, CountModule(), StoreA);

        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();
        run.GetProperty("completed").GetBoolean().ShouldBeFalse();
        run.GetProperty("canComplete").GetBoolean().ShouldBeFalse();
        run.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("name").GetString()).ShouldBe(["Kaffeemaschine", "Wechselgeld"]);
        var items = ItemIds(run).ToList();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Erika, null, HttpStatusCode.UnprocessableEntity);

        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{items[0]}", Erika, new { @checked = true }, HttpStatusCode.OK);
        var afterOne = await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{items[1]}", Erika, new { @checked = true }, HttpStatusCode.OK);
        afterOne.GetProperty("modules")[0].GetProperty("done").GetBoolean().ShouldBeTrue();
        afterOne.GetProperty("modules")[1].GetProperty("done").GetBoolean().ShouldBeFalse(); // not counted yet
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Erika, null, HttpStatusCode.UnprocessableEntity);

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Erika, Count(), HttpStatusCode.Created);
        (await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK)).GetProperty("canComplete").GetBoolean().ShouldBeTrue();

        var done = await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Erika, null, HttpStatusCode.OK);
        done.GetProperty("completed").GetBoolean().ShouldBeTrue();
        done.GetProperty("canComplete").GetBoolean().ShouldBeFalse();

        // read-only afterwards; a second start the same day gives the same run
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{items[0]}", Erika, new { @checked = false }, HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Erika, Count(), HttpStatusCode.Conflict);
        (await StartRunAsync(api, Ben, StoreA)).GetProperty("id").GetGuid().ShouldBe(runId);
        (await SendAsync(api, HttpMethod.Get, "/api/closing/stores", Erika, null, HttpStatusCode.OK)).GetProperty("stores").EnumerateArray()
            .Single(s => s.GetProperty("id").GetGuid() == StoreA).GetProperty("state").GetString().ShouldBe("done");
    }

    [Fact]
    public async Task A_person_of_another_store_may_carry_out_the_closing_and_unticking_reopens_the_point()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Kaffeemaschine", "Reinigen"), StoreA);

        var run = await StartRunAsync(api, Ben, StoreA); // Ben's main store is B
        var runId = run.GetProperty("id").GetGuid();
        var item = ItemIds(run).Single();

        (await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{item}", Ben, new { @checked = true }, HttpStatusCode.OK)).GetProperty("canComplete").GetBoolean().ShouldBeTrue();
        (await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{item}", Erika, new { @checked = false }, HttpStatusCode.OK)).GetProperty("canComplete").GetBoolean().ShouldBeFalse();
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{Guid.NewGuid()}", Ben, new { @checked = true }, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{item}", Ben, new { }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{Guid.NewGuid()}/items/{item}", Ben, new { @checked = true }, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_run_keeps_the_modules_it_started_with()
    {
        var api = await StartedAsync();
        var coffee = await CreateModuleAsync(api, Checklist("Kaffeemaschine", "Reinigen"), StoreA);
        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();

        await SendAsync(api, HttpMethod.Put, $"/api/closing/modules/{coffee}", It, Checklist("Kaffeemaschine", "Reinigen", "Neuer Punkt"), HttpStatusCode.OK);
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        await SendAsync(api, HttpMethod.Delete, $"/api/closing/modules/{coffee}", It, null, HttpStatusCode.NoContent);

        var again = await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK);
        again.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("name").GetString()).ShouldBe(["Kaffeemaschine"]);
        ItemIds(again).Count().ShouldBe(1);
        (await StartRunAsync(api, Ben, StoreA)).GetProperty("modules").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task The_next_day_starts_a_new_run()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        var first = (await StartRunAsync(api, Erika, StoreA)).GetProperty("id").GetGuid();

        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromDays(1));
        var second = await StartRunAsync(api, Erika, StoreA);

        second.GetProperty("id").GetGuid().ShouldNotBe(first);
        second.GetProperty("completed").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_run_of_an_earlier_day_takes_no_counts_but_can_still_be_ticked_and_completed_after_midnight()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        await CreateModuleAsync(api, CountModule(), StoreA);
        await CreateModuleAsync(api, new { name = "Losbestand", kind = "Embedded", embeddedKey = "lottery-stock" }, StoreA);
        await CreateModuleAsync(api, new { name = "Geldzählung", kind = "Embedded", embeddedKey = "money-count" }, StoreA);
        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();

        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromHours(10)); // 2026-10-24 00:00 in Berlin

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Erika, Count(), HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/lottery-stock", Erika, Stock(), HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Erika, Notes(), HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{ItemIds(run).Single()}", Erika, new { @checked = true }, HttpStatusCode.OK);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.ChangeCounts.CountAsync()).ShouldBe(0);
        (await db.LotteryStocks.CountAsync()).ShouldBe(0);
        (await db.MoneyCounts.CountAsync()).ShouldBe(0);
    }

    // ------------------------------------------------------------------ embedded change money

    [Fact]
    public async Task The_embedded_count_uses_the_rules_of_the_change_money_and_says_nothing_about_differences()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, CountModule(), StoreA);
        var runId = (await StartRunAsync(api, Ben, StoreA)).GetProperty("id").GetGuid(); // Ben counts away from his main store

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Ben, new { rolls = new { }, otherAmount = (decimal?)null }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Ben, Count(other: 1.234m), HttpStatusCode.UnprocessableEntity);

        var answer = await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Ben, Count(), HttpStatusCode.Created);
        answer.GetProperty("correction").GetBoolean().ShouldBeFalse();
        answer.GetRawText().ShouldNotContain("ifference");
        (await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Ben, Count(rolls: 6), HttpStatusCode.Created)).GetProperty("correction").GetBoolean().ShouldBeTrue();

        using var scope = api.Services.CreateScope();
        var counts = await scope.ServiceProvider.GetRequiredService<PortalDbContext>().ChangeCounts.ToListAsync();
        counts.Count.ShouldBe(2);
        counts.ShouldAllBe(c => c.StoreId == StoreA && c.CountedBy == Ben);
    }

    [Fact]
    public async Task A_closing_without_the_change_money_module_takes_no_count()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        var runId = (await StartRunAsync(api, Erika, StoreA)).GetProperty("id").GetGuid();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Erika, Count(), HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{Guid.NewGuid()}/change-count", Erika, Count(), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_count_made_earlier_today_already_counts_for_the_embedded_module()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, CountModule(), StoreA);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.ClosingRunOwn), TestGrant.Everywhere(PortalPrivileges.ChangeCountSubmitOwn));
        await SendAsync(api, HttpMethod.Post, "/api/change-counts", Erika, new { storeId = StoreA, rolls = Keys.ToDictionary(k => k, _ => 3), otherAmount = 10m }, HttpStatusCode.Created);

        var run = await StartRunAsync(api, Erika, StoreA);

        run.GetProperty("modules")[0].GetProperty("done").GetBoolean().ShouldBeTrue();
        run.GetProperty("canComplete").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task The_change_money_step_is_one_count_per_store_whatever_registers_it_has()
    {
        var api = await StartedAsync();
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");
        await CreateModuleAsync(api, CountModule(), StoreA);
        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();
        run.GetProperty("modules")[0].GetProperty("registers").GetArrayLength().ShouldBe(0);

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Erika, Count(), HttpStatusCode.Created);

        var after = await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK);
        after.GetProperty("modules")[0].GetProperty("done").GetBoolean().ShouldBeTrue();
        after.GetProperty("canComplete").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task The_money_count_step_is_done_only_when_every_active_register_is_counted_and_a_deactivated_one_is_not_needed()
    {
        var api = await StartedAsync();
        var second = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");
        await CreateModuleAsync(api, new { name = "Geldzählung", kind = "Embedded", embeddedKey = "money-count" }, StoreA);
        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();

        run.GetProperty("modules")[0].GetProperty("registers").GetArrayLength().ShouldBe(2);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Erika, Notes(), HttpStatusCode.Created);
        var afterOne = await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK);
        afterOne.GetProperty("modules")[0].GetProperty("done").GetBoolean().ShouldBeFalse();
        afterOne.GetProperty("modules")[0].GetProperty("registers").EnumerateArray().Select(x => x.GetProperty("counted").GetBoolean()).ShouldBe([true, false]);

        (await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, second, new { active = false })).Dispose();
        var afterOff = await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK);
        afterOff.GetProperty("modules")[0].GetProperty("done").GetBoolean().ShouldBeTrue();
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Erika, Notes(register: second), HttpStatusCode.UnprocessableEntity); // deactivated
    }

    [Fact]
    public async Task A_store_without_registers_counts_the_change_money_but_can_never_finish_the_money_count()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, CountModule(), StoreC);
        await CreateModuleAsync(api, new { name = "Geldzählung", kind = "Embedded", embeddedKey = "money-count" }, StoreC);
        var run = await StartRunAsync(api, Erika, StoreC);
        var runId = run.GetProperty("id").GetGuid();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Erika, Count(), HttpStatusCode.Created);

        var after = await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK);
        after.GetProperty("modules")[0].GetProperty("done").GetBoolean().ShouldBeTrue();
        after.GetProperty("modules")[1].GetProperty("registers").GetArrayLength().ShouldBe(0);
        after.GetProperty("modules")[1].GetProperty("done").GetBoolean().ShouldBeFalse();
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Erika, null, HttpStatusCode.UnprocessableEntity);

        // the key box is no register to count
        var keyBox = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreC, "Schlüssel", "keybox");
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Erika, Notes(register: keyBox), HttpStatusCode.UnprocessableEntity);
    }

    // ------------------------------------------------------------------ embedded lottery stock

    private static object Stock(int tickets = 5, decimal amount = 12.50m) =>
        new { values = Portal.Core.LotteryStocks.LotteryStockRules.Keys.ToDictionary(k => k, k => Portal.Core.LotteryStocks.LotteryStockRules.IsTickets(k) ? (decimal)tickets : amount) };

    [Fact]
    public async Task The_embedded_lottery_stock_is_a_mandatory_module_that_the_wizard_fills_for_the_store_of_the_run()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, new { name = "Losbestand", kind = "Embedded", embeddedKey = "lottery-stock" }, StoreA);
        var run = await StartRunAsync(api, Ben, StoreA);
        var runId = run.GetProperty("id").GetGuid();
        run.GetProperty("canComplete").GetBoolean().ShouldBeFalse();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/lottery-stock", Ben, new { values = new { } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/change-count", Ben, Count(), HttpStatusCode.Conflict); // no change money module in this run

        var answer = await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/lottery-stock", Ben, Stock(), HttpStatusCode.Created);
        answer.GetProperty("correction").GetBoolean().ShouldBeFalse();
        (await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Ben, null, HttpStatusCode.OK)).GetProperty("canComplete").GetBoolean().ShouldBeTrue();
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Ben, null, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/lottery-stock", Ben, Stock(), HttpStatusCode.Conflict); // completed

        using var scope = api.Services.CreateScope();
        var stocks = await scope.ServiceProvider.GetRequiredService<PortalDbContext>().LotteryStocks.ToListAsync();
        stocks.ShouldHaveSingleItem().StoreId.ShouldBe(StoreA);
    }

    [Fact]
    public async Task A_closing_without_the_lottery_stock_module_takes_no_stock()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        var runId = (await StartRunAsync(api, Erika, StoreA)).GetProperty("id").GetGuid();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/lottery-stock", Erika, Stock(), HttpStatusCode.Conflict);
    }

    // ------------------------------------------------------------------ embedded money count

    private object Notes(int notes = 5, Guid? register = null) =>
        new { registerId = register ?? registerA, values = Portal.Core.MoneyCounts.MoneyCountRules.Keys.ToDictionary(k => k, _ => (decimal)notes) };

    [Fact]
    public async Task The_embedded_money_count_is_a_mandatory_module_that_the_wizard_fills_for_the_store_of_the_run()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, new { name = "Geldzählung", kind = "Embedded", embeddedKey = "money-count" }, StoreA);
        var run = await StartRunAsync(api, Ben, StoreA);
        var runId = run.GetProperty("id").GetGuid();
        run.GetProperty("canComplete").GetBoolean().ShouldBeFalse();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Ben, new { registerId = registerA, values = new { } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/lottery-stock", Ben, Stock(), HttpStatusCode.Conflict); // no lottery module in this run

        var answer = await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Ben, Notes(), HttpStatusCode.Created);
        answer.GetProperty("correction").GetBoolean().ShouldBeFalse();
        (await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Ben, null, HttpStatusCode.OK)).GetProperty("canComplete").GetBoolean().ShouldBeTrue();
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Ben, null, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Ben, Notes(), HttpStatusCode.Conflict); // completed

        using var scope = api.Services.CreateScope();
        var counts = await scope.ServiceProvider.GetRequiredService<PortalDbContext>().MoneyCounts.ToListAsync();
        counts.ShouldHaveSingleItem().StoreId.ShouldBe(StoreA);
    }

    [Fact]
    public async Task A_closing_without_the_money_count_module_takes_no_count()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        var runId = (await StartRunAsync(api, Erika, StoreA)).GetProperty("id").GetGuid();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Erika, Notes(), HttpStatusCode.Conflict);
    }

    // ------------------------------------------------------------------ signature

    private const string SignaturePng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static object Sign(string? png = SignaturePng) => new { signature = png };

    [Fact]
    public async Task The_signature_is_always_the_last_step_whatever_its_position_and_comes_only_after_everything_else()
    {
        var api = await StartedAsync();
        // the signature is created first, so by position it would come first
        var signature = await CreateModuleAsync(api, new { name = "Unterschrift", kind = "Embedded", embeddedKey = "signature" }, StoreA);
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        await CreateModuleAsync(api, new { name = "Geldzählung", kind = "Embedded", embeddedKey = "money-count" }, StoreA);

        var admin = await SendAsync(api, HttpMethod.Get, "/api/closing/modules", It, null, HttpStatusCode.OK);
        admin.EnumerateArray().Last().GetProperty("id").GetGuid().ShouldBe(signature);

        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();
        run.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("name").GetString()).ToArray().ShouldBe(["Licht", "Geldzählung", "Unterschrift"]);

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign(), HttpStatusCode.Conflict); // nothing else done yet
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{ItemIds(run).Single()}", Erika, new { @checked = true }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign(), HttpStatusCode.Conflict); // the count is still open
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/money-count", Erika, Notes(), HttpStatusCode.Created);

        var ready = await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}", Erika, null, HttpStatusCode.OK);
        ready.GetProperty("canComplete").GetBoolean().ShouldBeFalse(); // the signature is open
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Erika, null, HttpStatusCode.UnprocessableEntity);

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign(""), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign(Convert.ToBase64String("kein Bild"u8.ToArray())), HttpStatusCode.UnprocessableEntity);
        var signed = await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign("data:image/png;base64," + SignaturePng), HttpStatusCode.OK);
        signed.GetProperty("canComplete").GetBoolean().ShouldBeTrue();
        signed.GetProperty("modules").EnumerateArray().Last().GetProperty("done").GetBoolean().ShouldBeTrue();

        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", Erika, null, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign(), HttpStatusCode.Conflict); // completed
    }

    [Fact]
    public async Task Un_ticking_a_point_takes_the_signature_away_and_only_the_head_office_opens_it()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        await CreateModuleAsync(api, new { name = "Unterschrift", kind = "Embedded", embeddedKey = "signature" }, StoreA);
        var run = await StartRunAsync(api, Erika, StoreA);
        var runId = run.GetProperty("id").GetGuid();
        var item = ItemIds(run).Single();
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{item}", Erika, new { @checked = true }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Erika, Sign(), HttpStatusCode.OK);

        using (var image = await api.SendAsync(HttpMethod.Get, $"/api/closing/runs/{runId}/signature", It))
        {
            image.StatusCode.ShouldBe(HttpStatusCode.OK);
            image.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        }

        await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}/signature", Erika, null, HttpStatusCode.Forbidden);

        var reopened = await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{item}", Erika, new { @checked = false }, HttpStatusCode.OK);
        reopened.GetProperty("modules").EnumerateArray().Last().GetProperty("done").GetBoolean().ShouldBeFalse();
        await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runId}/signature", It, null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_closing_without_the_signature_module_takes_no_signature_and_the_erasure_removes_signatures()
    {
        var api = await StartedAsync();
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA);
        var plain = (await StartRunAsync(api, Erika, StoreA)).GetProperty("id").GetGuid();
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{plain}/signature", Erika, Sign(), HttpStatusCode.Conflict);

        await CreateModuleAsync(api, new { name = "Unterschrift", kind = "Embedded", embeddedKey = "signature" }, StoreB);
        var run = await StartRunAsync(api, Ben, StoreB);
        var runId = run.GetProperty("id").GetGuid();
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", Ben, Sign(), HttpStatusCode.OK);

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Ben));

        using var scope = api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().ClosingRunSignatures.CountAsync()).ShouldBe(0);
    }

    // ------------------------------------------------------------------ statistics

    private static async Task<Guid> CompletedWithSignatureAsync(PortalApi api, Guid person, Guid store)
    {
        var run = await StartRunAsync(api, person, store);
        var runId = run.GetProperty("id").GetGuid();
        await SendAsync(api, HttpMethod.Put, $"/api/closing/runs/{runId}/items/{ItemIds(run).Single()}", person, new { @checked = true }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/signature", person, Sign(), HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/closing/runs/{runId}/complete", person, null, HttpStatusCode.OK);
        return runId;
    }

    [Fact]
    public async Task The_statistics_need_their_own_privilege_and_nobody_else_gets_them()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Get, "/api/closing/statistics", null, null, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Get, "/api/closing/statistics", Erika, null, HttpStatusCode.Forbidden); // may run, may not read
        await SendAsync(api, HttpMethod.Get, "/api/closing/statistics", It, null, HttpStatusCode.Forbidden); // maintains the modules, may not read the statistics
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ClosingReadStatistics));
        await SendAsync(api, HttpMethod.Get, "/api/closing/statistics", Revisor, null, HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_statistics_count_the_stores_that_completed_only_began_or_did_not_start_and_show_who_signed()
    {
        var api = await StartedAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ClosingReadStatistics));
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA, StoreB);
        await CreateModuleAsync(api, new { name = "Unterschrift", kind = "Embedded", embeddedKey = "signature" }, StoreA);

        var runA = await CompletedWithSignatureAsync(api, Erika, StoreA);
        await StartRunAsync(api, Ben, StoreB); // began, did not complete

        var stat = await SendAsync(api, HttpMethod.Get, "/api/closing/statistics", Revisor, null, HttpStatusCode.OK);
        var today = stat.GetProperty("todayStat");
        today.GetProperty("expected").GetInt32().ShouldBe(2);
        today.GetProperty("completed").GetInt32().ShouldBe(1);
        today.GetProperty("started").GetInt32().ShouldBe(1);
        today.GetProperty("notYet").GetInt32().ShouldBe(0);
        stat.GetProperty("range").GetProperty("completedPercent").GetInt32().ShouldBe(2); // 1 completed of 60 store days: 29 days gone without a run for both stores, plus today for both (both started)

        var stores = stat.GetProperty("stores").EnumerateArray().ToDictionary(s => s.GetProperty("number").GetString()!);
        stores["017"].GetProperty("todayState").GetString().ShouldBe("done");
        stores["018"].GetProperty("todayState").GetString().ShouldBe("open");
        stores["018"].GetProperty("completed").GetInt32().ShouldBe(0);

        var runs = stat.GetProperty("runs").EnumerateArray().ToList();
        runs.Count.ShouldBe(2);
        var signed = runs.Single(r => r.GetProperty("id").GetGuid() == runA);
        signed.GetProperty("needsSignature").GetBoolean().ShouldBeTrue();
        signed.GetProperty("signedBy").GetString().ShouldBe("Erika Mustermann");
        signed.GetProperty("completed").GetBoolean().ShouldBeTrue();
        var open = runs.Single(r => r.GetProperty("id").GetGuid() != runA);
        open.GetProperty("needsSignature").GetBoolean().ShouldBeFalse();
        open.GetProperty("signedAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_statistics_and_the_signature_are_limited_to_the_stores_of_the_privilege()
    {
        var api = await StartedAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ClosingReadStatistics));
        var onlyA = Guid.Parse("00000000-0000-0000-0000-0000000000f9");
        api.Grant(onlyA, new TestGrant(PortalPrivileges.ClosingReadStatistics, StoreIds: [StoreA]));
        await CreateModuleAsync(api, Checklist("Licht", "Ausschalten"), StoreA, StoreB);
        await CreateModuleAsync(api, new { name = "Unterschrift", kind = "Embedded", embeddedKey = "signature" }, StoreA, StoreB);
        var runA = await CompletedWithSignatureAsync(api, Erika, StoreA);
        var runB = await CompletedWithSignatureAsync(api, Ben, StoreB);

        var stat = await SendAsync(api, HttpMethod.Get, "/api/closing/statistics", onlyA, null, HttpStatusCode.OK);
        stat.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("number").GetString()).ToArray().ShouldBe(["017"]);
        stat.GetProperty("runs").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray().ShouldBe([runA]);
        await SendAsync(api, HttpMethod.Get, $"/api/closing/statistics?storeId={StoreB}", onlyA, null, HttpStatusCode.Forbidden);

        using (var own = await api.SendAsync(HttpMethod.Get, $"/api/closing/runs/{runA}/signature", onlyA))
        {
            own.StatusCode.ShouldBe(HttpStatusCode.OK);
            own.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        }

        await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runB}/signature", onlyA, null, HttpStatusCode.NotFound); // another store
        foreach (var reader in new[] { Revisor, It }) // everywhere, and the Head Office of the modules
        {
            using var picture = await api.SendAsync(HttpMethod.Get, $"/api/closing/runs/{runB}/signature", reader);
            picture.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await SendAsync(api, HttpMethod.Get, $"/api/closing/runs/{runB}/signature", Erika, null, HttpStatusCode.Forbidden);
    }
}
