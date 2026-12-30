using Portal.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.Json;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The Kassenregister (Filialbetrieb): the seals of the registers and the key box of a store. The entries themselves are master data (decision 66, see
/// <c>StoreRegisterEndpointTests</c>); here they are sealed and unsealed. Rights are scopable by store.
/// </summary>
public sealed class CashRegisterEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static Task<JsonElement> CreateAsync(PortalApi api, Guid person, Guid storeId, string name) =>
        CashRegisterTestHelpers.CreateStoreRegisterAsync(api, storeId, name, person: person);

    private static async Task SealAsync(PortalApi api, Guid id)
    {
        using var response = await CashRegisterTestHelpers.SealAsync(api, id, Hanna);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> ListAsync(PortalApi api, Guid person, string query = "")
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/cash-registers" + query, person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    [Fact]
    public async Task The_erasure_of_a_person_keeps_registers_and_photos_but_no_longer_names_them()
    {
        await using var api = await StartAsync(postgres);
        var id = (await CreateAsync(api, Hanna, StoreA, "Kasse 1")).GetProperty("id").GetGuid();
        await SealAsync(api, id);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.CashRegisters.SingleAsync()).SealAttachedBy.ShouldBe(Hanna);
        }

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Hanna));

        using var after = api.Services.CreateScope();
        var data = after.ServiceProvider.GetRequiredService<PortalDbContext>();
        var register = await data.CashRegisters.SingleAsync();
        register.LastRecordedBy.ShouldNotBe(Hanna);
        register.StateChangedBy.ShouldNotBe(Hanna);
        register.SealAttachedBy.ShouldBeNull();
        register.IsSealed.ShouldBeTrue();
        register.SealPhotoId.ShouldNotBeNull();
        (await data.CashRegisterEvents.Where(e => e.By == Hanna || e.AttachedBy == Hanna).CountAsync()).ShouldBe(0);
        (await data.CashRegisterPhotos.Where(p => p.UploadedBy == Hanna).CountAsync()).ShouldBe(0);
        (await data.CashRegisterPhotos.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_recorded_register_is_listed_not_sealed_with_the_initials_of_who_recorded_it()
    {
        await using var api = await StartAsync(postgres);
        await CreateAsync(api, Hanna, StoreA, "Kasse 1");
        var data = await ListAsync(api, Hanna);
        var item = data.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("sealed").GetBoolean().ShouldBeFalse();
        item.GetProperty("recordedBy").GetString().ShouldBe("HA");
        item.GetProperty("name").GetString().ShouldBe("Kasse 1");
        item.GetProperty("storeNumber").GetString().ShouldBe("017");
        item.GetProperty("storeName").GetString().ShouldBe("Store A");
        item.GetProperty("lastRecordedAt").GetDateTimeOffset().ShouldBe(Start);
    }

    [Fact]
    public async Task The_summary_counts_the_open_stores_in_reach_and_the_registers_by_status()
    {
        await using var api = await StartAsync(postgres);
        await CreateAsync(api, Hanna, StoreA, "Kasse 1");
        var second = await CreateAsync(api, Hanna, StoreB, "Kasse 1");
        using var seal = await CashRegisterTestHelpers.SealAsync(api, second.GetProperty("id").GetGuid(), Hanna);
        seal.StatusCode.ShouldBe(HttpStatusCode.OK);

        var summary = (await ListAsync(api, Hanna)).GetProperty("summary");

        summary.GetProperty("stores").GetInt32().ShouldBe(3); // A, B, C (D is closed)
        summary.GetProperty("registers").GetInt32().ShouldBe(2);
        summary.GetProperty("sealed").GetInt32().ShouldBe(1);
        summary.GetProperty("notSealed").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task Renewing_the_seal_seals_and_renaming_keeps_the_state()
    {
        await using var api = await StartAsync(postgres);
        var id = (await CreateAsync(api, Hanna, StoreA, "Kasse 1")).GetProperty("id").GetGuid();

        using var seal = await CashRegisterTestHelpers.SealAsync(api, id, Hanna);
        (await DataAsync(seal)).GetProperty("sealed").GetBoolean().ShouldBeTrue();

        using var edit = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "Kasse eins" });
        edit.StatusCode.ShouldBe(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync());
        (await DataAsync(edit)).GetProperty("name").GetString().ShouldBe("Kasse eins");
        var item = (await ListAsync(api, Hanna)).GetProperty("items").EnumerateArray().Single();
        item.GetProperty("sealed").GetBoolean().ShouldBeTrue();
        item.GetProperty("name").GetString().ShouldBe("Kasse eins");
    }

    [Fact]
    public async Task Lifting_the_seal_has_its_own_action_and_does_nothing_if_there_is_no_seal()
    {
        await using var api = await StartAsync(postgres);
        var id = (await CreateAsync(api, Hanna, StoreA, "Kasse 1")).GetProperty("id").GetGuid();
        await SealAsync(api, id);

        using var unseal = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{id}/unseal", Hanna);
        unseal.StatusCode.ShouldBe(HttpStatusCode.OK, await unseal.Content.ReadAsStringAsync());
        (await DataAsync(unseal)).GetProperty("sealed").GetBoolean().ShouldBeFalse();
        using var twice = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{id}/unseal", Hanna);
        twice.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var history = await api.SendAsync(HttpMethod.Get, $"/api/cash-registers/history?storeId={StoreA}", Hanna);
        (await DataAsync(history)).EnumerateArray().Select(e => e.GetProperty("kind").GetString()).ShouldBe(["unsealed", "sealed", "recorded"]);
    }

    [Fact]
    public async Task The_state_is_a_flag_that_moves_only_by_the_actions_and_a_renewed_seal_stays_sealed()
    {
        await using var api = await StartAsync(postgres);
        var id = (await CreateAsync(api, Hanna, StoreA, "Kasse 1")).GetProperty("id").GetGuid();

        async Task<bool> IsSealedAsync() =>
            (await ListAsync(api, Hanna)).GetProperty("items").EnumerateArray().Single().GetProperty("sealed").GetBoolean();

        (await IsSealedAsync()).ShouldBeFalse();
        await SealAsync(api, id);
        await SealAsync(api, id); // renewing a seal that is there stays sealed
        (await IsSealedAsync()).ShouldBeTrue();
        using (var rename = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "Kasse eins" }))
        {
            rename.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await IsSealedAsync()).ShouldBeTrue(); // renaming does not touch the state
        (await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{id}/unseal", Hanna)).Dispose();
        (await IsSealedAsync()).ShouldBeFalse();

        using var history = await api.SendAsync(HttpMethod.Get, $"/api/cash-registers/history?storeId={StoreA}", Hanna);
        (await DataAsync(history)).EnumerateArray().Select(e => e.GetProperty("kind").GetString())
            .ShouldBe(["unsealed", "changed", "sealed", "sealed", "recorded"]);
    }

    [Fact]
    public async Task Lifting_the_seal_needs_the_right_to_record_and_a_register_in_reach()
    {
        await using var api = await StartAsync(postgres);
        var own = (await CreateAsync(api, Hanna, StoreA, "Kasse A")).GetProperty("id").GetGuid();
        var foreign = (await CreateAsync(api, Hanna, StoreB, "Kasse B")).GetProperty("id").GetGuid();
        api.Grant(Erika, new TestGrant(PortalPrivileges.CashRegisterRead, Unrestricted: true), new TestGrant(PortalPrivileges.CashRegisterRecord, StoreIds: [StoreA]));
        api.Grant(Ben, new TestGrant(PortalPrivileges.CashRegisterRead, Unrestricted: true));

        using var readOnly = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{own}/unseal", Ben);
        using var outOfReach = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{foreign}/unseal", Erika);
        using var unknown = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{Guid.NewGuid()}/unseal", Hanna);
        using var anonymous = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{own}/unseal", null);
        using var fine = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{own}/unseal", Erika);

        readOnly.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        outOfReach.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        fine.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_history_lists_every_step_newest_first_and_can_be_limited_to_a_store()
    {
        await using var api = await StartAsync(postgres);
        var id = (await CreateAsync(api, Hanna, StoreA, "Kasse 1")).GetProperty("id").GetGuid();
        await CreateAsync(api, Hanna, StoreB, "Kasse 1");
        (await CashRegisterTestHelpers.SealAsync(api, id, Hanna)).Dispose();

        using var one = await api.SendAsync(HttpMethod.Get, $"/api/cash-registers/history?storeId={StoreA}", Hanna);
        using var all = await api.SendAsync(HttpMethod.Get, "/api/cash-registers/history", Hanna);

        (await DataAsync(one)).EnumerateArray().Select(e => e.GetProperty("kind").GetString()).ShouldBe(["sealed", "recorded"]);
        (await DataAsync(all)).GetArrayLength().ShouldBe(3);
    }

    [Fact]
    public async Task Without_a_privilege_there_is_nothing_and_without_signing_in_there_is_401()
    {
        await using var api = await StartAsync(postgres);

        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/cash-registers", null);
        using var nobody = await api.SendAsync(HttpMethod.Get, "/api/cash-registers", Ben);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        nobody.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Reading_alone_does_not_allow_sealing_or_changing_the_entries()
    {
        await using var api = await StartAsync(postgres);
        var id = (await CreateAsync(api, Hanna, StoreA, "Kasse 1")).GetProperty("id").GetGuid();
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.CashRegisterRead));

        using var seal = await CashRegisterTestHelpers.SealAsync(api, id, Erika);
        using var unseal = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{id}/unseal", Erika);
        using var rename = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "X" }, Erika);
        using var create = await api.SendAsync(HttpMethod.Post, "/api/store-registers", Erika, new { storeId = StoreA, name = "Neu", kind = "register" });

        seal.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unseal.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        rename.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        create.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_reach_limits_the_list_the_summary_and_the_history_to_the_stores_of_the_privilege()
    {
        await using var api = await StartAsync(postgres);
        await CreateAsync(api, Hanna, StoreA, "Kasse A");
        await CreateAsync(api, Hanna, StoreB, "Kasse B");
        api.Grant(Erika, new TestGrant(PortalPrivileges.CashRegisterRead, StoreIds: [StoreA]));

        var data = await ListAsync(api, Erika);

        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ShouldBe(["Kasse A"]);
        data.GetProperty("summary").GetProperty("stores").GetInt32().ShouldBe(1);
        data.GetProperty("stores").GetArrayLength().ShouldBe(1);
        using var foreign = await api.SendAsync(HttpMethod.Get, $"/api/cash-registers/history?storeId={StoreB}", Erika);
        foreign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using var own = await api.SendAsync(HttpMethod.Get, "/api/cash-registers/history", Erika);
        (await DataAsync(own)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_register_of_a_store_out_of_reach_cannot_be_sealed()
    {
        await using var api = await StartAsync(postgres);
        var foreign = (await CreateAsync(api, Hanna, StoreB, "Kasse B")).GetProperty("id").GetGuid();
        var own = (await CreateAsync(api, Hanna, StoreA, "Kasse A")).GetProperty("id").GetGuid();
        api.Grant(Erika,
            new TestGrant(PortalPrivileges.CashRegisterRead, StoreIds: [StoreA]),
            new TestGrant(PortalPrivileges.CashRegisterRecord, StoreIds: [StoreA]));

        using var seal = await CashRegisterTestHelpers.SealAsync(api, foreign, Erika);
        using var fine = await CashRegisterTestHelpers.SealAsync(api, own, Erika);

        seal.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        fine.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_unknown_register_is_404()
    {
        await using var api = await StartAsync(postgres);

        using var seal = await CashRegisterTestHelpers.SealAsync(api, Guid.NewGuid(), Hanna);
        using var unseal = await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{Guid.NewGuid()}/unseal", Hanna);

        seal.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unseal.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_list_can_be_filtered_by_store()
    {
        await using var api = await StartAsync(postgres);
        await CreateAsync(api, Hanna, StoreA, "Kasse A");
        await CreateAsync(api, Hanna, StoreB, "Kasse B");

        var data = await ListAsync(api, Hanna, $"?storeId={StoreB}");

        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ShouldBe(["Kasse B"]);
        data.GetProperty("summary").GetProperty("registers").GetInt32().ShouldBe(2); // the summary is about everything in reach
    }
}
