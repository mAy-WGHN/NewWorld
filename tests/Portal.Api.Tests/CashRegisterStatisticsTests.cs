using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The statistic of the Kassenregister (Statistik): per store the registers with and without a seal, since when registers are without one, and the seals set and lifted per
/// month. Own privilege <c>cashregister:read-statistics</c>, scopable by store; the district leaders see their district. The clock is Friday 2026-10-23, 12:00 UTC.
/// </summary>
public sealed class CashRegisterStatisticsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid District = Guid.Parse("00000000-0000-0000-0000-0000000d1800");

    private static async Task<Guid> CreateAsync(PortalApi api, Guid storeId, string name)
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/cash-registers", Hanna, new { storeId, name });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await DataAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task SealAsync(PortalApi api, Guid id)
    {
        using var response = await CashRegisterTestHelpers.SealAsync(api, id, Hanna);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> StatisticsAsync(PortalApi api, Guid? person, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/cash-registers/statistics", person);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return response.IsSuccessStatusCode ? await DataAsync(response) : default;
    }

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        var kassenA = await CreateAsync(api, StoreA, "Kasse 1");
        await CreateAsync(api, StoreA, "Kasse 2");
        await CreateAsync(api, StoreB, "Kasse 1");
        await SealAsync(api, kassenA);
        return api;
    }

    [Fact]
    public async Task Counts_the_registers_per_store_with_the_seal_and_since_when_one_is_without()
    {
        var api = await StartedAsync();
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.CashRegisterReadStatistics));

        var data = await StatisticsAsync(api, Erika);

        var summary = data.GetProperty("summary");
        summary.GetProperty("registers").GetInt32().ShouldBe(3);
        summary.GetProperty("sealed").GetInt32().ShouldBe(1);
        summary.GetProperty("notSealed").GetInt32().ShouldBe(2);
        var stores = data.GetProperty("stores").EnumerateArray().ToDictionary(s => s.GetProperty("storeId").GetGuid());
        stores[StoreA].GetProperty("registers").GetInt32().ShouldBe(2);
        stores[StoreA].GetProperty("sealed").GetInt32().ShouldBe(1);
        stores[StoreA].GetProperty("notSealed").GetInt32().ShouldBe(1);
        stores[StoreA].GetProperty("notSealedSince").GetDateTimeOffset().ShouldBe(Start);
        stores[StoreB].GetProperty("notSealed").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task A_store_with_all_registers_sealed_has_no_date()
    {
        await using var api = await StartAsync(postgres);
        await SealAsync(api, await CreateAsync(api, StoreA, "Kasse 1"));
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.CashRegisterReadStatistics));

        var store = (await StatisticsAsync(api, Erika)).GetProperty("stores").EnumerateArray().Single();

        store.GetProperty("notSealed").GetInt32().ShouldBe(0);
        store.GetProperty("notSealedSince").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Counts_the_seals_set_and_lifted_per_month_for_the_last_twelve_months()
    {
        var api = await StartedAsync();
        var clock = api.Services.GetRequiredService<FakeTimeProvider>();
        using (var lift = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{await CreateAsync(api, StoreC, "Kasse 9")}/unseal", Hanna))
        {
            lift.StatusCode.ShouldBe(HttpStatusCode.OK); // never sealed: nothing to lift, no event
        }

        clock.Advance(TimeSpan.FromDays(10)); // November
        var id = await CreateAsync(api, StoreC, "Kasse 10");
        await SealAsync(api, id);
        using (var lift = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{id}/unseal", Hanna))
        {
            lift.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.CashRegisterReadStatistics));
        var months = (await StatisticsAsync(api, Erika)).GetProperty("months").EnumerateArray().ToList();

        months.Count.ShouldBe(12);
        months[^1].GetProperty("month").GetString().ShouldBe("2026-11");
        months[^1].GetProperty("sealed").GetInt32().ShouldBe(1);
        months[^1].GetProperty("unsealed").GetInt32().ShouldBe(1);
        months[^2].GetProperty("month").GetString().ShouldBe("2026-10");
        months[^2].GetProperty("sealed").GetInt32().ShouldBe(1); // the seal of the first register
        months[0].GetProperty("month").GetString().ShouldBe("2025-12");
    }

    [Fact]
    public async Task Needs_the_own_privilege_and_stays_within_the_stores_of_it()
    {
        var api = await StartedAsync();
        api.Grant(Erika, new TestGrant(PortalPrivileges.CashRegisterReadStatistics, [StoreB]));
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.CashRegisterRead)); // may look at the list, not at the statistic

        await StatisticsAsync(api, null, HttpStatusCode.Unauthorized);
        await StatisticsAsync(api, Ben, HttpStatusCode.Forbidden);
        var data = await StatisticsAsync(api, Erika);

        data.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("storeId").GetGuid()).ShouldBe([StoreB]);
        data.GetProperty("summary").GetProperty("registers").GetInt32().ShouldBe(1);
        data.GetProperty("months").EnumerateArray().Sum(m => m.GetProperty("sealed").GetInt32()).ShouldBe(0); // the seal of store A is out of reach
    }

    [Fact]
    public async Task The_district_leader_sees_the_stores_of_the_district_without_the_privilege()
    {
        var api = await StartedAsync();
        var structure = new
        {
            districts = new object[] { new { id = District, name = "Süd", leaderIds = new[] { It } } },
            regions = Array.Empty<object>(),
            stores = new object[] { new { storeId = StoreB, districtId = District, regionId = (Guid?)null } },
        };
        using (var response = await api.SendAsync(HttpMethod.Put, "/api/logbook/structure", Hanna, structure))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        }

        var data = await StatisticsAsync(api, It);

        data.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("storeId").GetGuid()).ShouldBe([StoreB]);
    }
}
