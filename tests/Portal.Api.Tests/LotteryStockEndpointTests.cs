using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portal.Core;
using Portal.Core.LotteryStocks;
using Portal.Infrastructure;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The daily lottery stock (decision 64). Erika counts for store A (<c>lotterystock:submit</c> for store A only), Ben for no store, Rita is the revision
/// (<c>lotterystock:read</c> everywhere), Ingo leads the district of store B (no privileges).
/// </summary>
public sealed class LotteryStockEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid District = Guid.Parse("00000000-0000-0000-0000-0000000d1700");

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        var structure = new
        {
            districts = new object[] { new { id = District, name = "Süd", leaderIds = new[] { It } } },
            regions = Array.Empty<object>(),
            stores = new object[] { new { storeId = StoreB, districtId = District, regionId = (Guid?)null } },
        };
        using var response = await api.SendAsync(HttpMethod.Put, "/api/logbook/structure", Hanna, structure);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        api.Grant(Erika, new TestGrant(PortalPrivileges.LotteryStockSubmit, StoreIds: [StoreA]));
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.LotteryStockRead));
        return api;
    }

    private static object Body(Guid? store, int tickets = 5, decimal amount = 12.50m, Action<Dictionary<string, decimal?>>? change = null)
    {
        var map = LotteryStockRules.Keys.ToDictionary(k => k, k => (decimal?)(LotteryStockRules.IsTickets(k) ? tickets : amount));
        change?.Invoke(map);
        return new { storeId = store, values = map };
    }

    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body, HttpStatusCode expected)
    {
        using var response = await api.SendAsync(method, url, person, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return response.IsSuccessStatusCode ? await DataAsync(response) : default;
    }

    [Fact]
    public async Task A_person_counts_for_the_own_store_and_a_second_count_the_same_day_is_a_correction()
    {
        var api = await StartedAsync();

        var form = await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks/form", Erika, null, HttpStatusCode.OK);
        form.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([StoreA]);
        form.GetProperty("stores")[0].GetProperty("countedToday").GetBoolean().ShouldBeFalse();

        var first = await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(StoreA), HttpStatusCode.Created);
        first.GetProperty("correction").GetBoolean().ShouldBeFalse();
        api.Services.GetRequiredService<Microsoft.Extensions.Time.Testing.FakeTimeProvider>().Advance(TimeSpan.FromMinutes(5));
        var second = await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(StoreA, tickets: 6), HttpStatusCode.Created);
        second.GetProperty("correction").GetBoolean().ShouldBeTrue();

        (await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks/form", Erika, null, HttpStatusCode.OK)).GetProperty("stores")[0].GetProperty("countedToday").GetBoolean().ShouldBeTrue();

        var list = await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks", Revisor, null, HttpStatusCode.OK);
        var items = list.GetProperty("items").EnumerateArray().ToList();
        items.Count.ShouldBe(2);
        items.Count(i => i.GetProperty("superseded").GetBoolean()).ShouldBe(1);
        items.Single(i => !i.GetProperty("superseded").GetBoolean()).GetProperty("values").GetProperty("tickets.bayernlos").GetDecimal().ShouldBe(6);
    }

    [Fact]
    public async Task Rights_decide_who_counts_and_who_reads()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks/form", Ben, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Ben, Body(StoreA), HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(StoreB), HttpStatusCode.Forbidden); // not a store of Erika
        await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks", Erika, null, HttpStatusCode.Forbidden); // counting is not reading
        await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks", null, null, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Every_employee_counts_for_the_own_main_store_with_the_own_privilege()
    {
        var api = await StartedAsync();
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.LotteryStockSubmitOwn));

        var form = await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks/form", Ben, null, HttpStatusCode.OK);
        form.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([StoreB]);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Ben, Body(StoreB), HttpStatusCode.Created);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Ben, Body(StoreA), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task District_leaders_always_read_the_stores_of_their_district()
    {
        var api = await StartedAsync();
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.LotteryStockSubmitOwn));
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Ben, Body(StoreB), HttpStatusCode.Created);

        var list = await SendAsync(api, HttpMethod.Get, "/api/lottery-stocks", It, null, HttpStatusCode.OK);
        list.GetProperty("items").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task An_incomplete_or_wrong_form_is_refused_and_nothing_is_stored()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(null), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(StoreA, change: m => m.Remove(LotteryStockRules.CashZReportKey)), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(StoreA, change: m => m[LotteryStockRules.TicketsKey("magic7")] = 1.5m), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/lottery-stocks", Erika, Body(StoreA, change: m => m["tickets.unknown"] = 1), HttpStatusCode.UnprocessableEntity);

        await using var scope = api.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().LotteryStocks.CountAsync()).ShouldBe(0);
    }
}
