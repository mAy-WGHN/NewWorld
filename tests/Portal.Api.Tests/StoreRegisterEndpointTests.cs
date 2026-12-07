using System.Net;
using System.Text.Json;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// "Filialen" under Verwalten (decision 66): the cash registers and the key box of a store are master data kept by the Head Office
/// (<c>storeregister:manage</c>, scopable by store). Hanna is the administration; Erika may manage store A only, Ben has no privilege.
/// </summary>
public sealed class StoreRegisterEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static Task<HttpResponseMessage> CreateRawAsync(PortalApi api, Guid? person, object body) =>
        api.SendAsync(HttpMethod.Post, "/api/store-registers", person, body);

    private static async Task<JsonElement> ListAsync(PortalApi api, Guid person, string query = "")
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-registers" + query, person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static async Task<List<string?>> HistoryAsync(PortalApi api, Guid storeId)
    {
        using var response = await api.SendAsync(HttpMethod.Get, $"/api/cash-registers/history?storeId={storeId}", Hanna);
        return [.. (await DataAsync(response)).EnumerateArray().Select(e => e.GetProperty("kind").GetString())];
    }

    // ------------------------------------------------------------------ creating

    [Fact]
    public async Task A_register_and_a_key_box_are_created_for_a_store_and_listed_with_their_kind()
    {
        await using var api = await StartAsync(postgres);

        var register = await CashRegisterTestHelpers.CreateStoreRegisterAsync(api, StoreA, "Kasse 1");
        var keyBox = await CashRegisterTestHelpers.CreateStoreRegisterAsync(api, StoreA, "Schlüsselbehälter", "keybox");

        register.GetProperty("kind").GetString().ShouldBe("register");
        register.GetProperty("active").GetBoolean().ShouldBeTrue();
        register.GetProperty("storeNumber").GetString().ShouldBe("017");
        keyBox.GetProperty("kind").GetString().ShouldBe("keybox");
        var data = await ListAsync(api, Hanna);
        data.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("name").GetString(), i.GetProperty("kind").GetString())).ShouldBe([("Kasse 1", "register"), ("Schlüsselbehälter", "keybox")]);
        data.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([StoreA, StoreB, StoreC]); // D is closed
    }

    [Fact]
    public async Task A_new_entry_is_listed_in_the_cash_register_list_not_sealed_and_recorded_in_the_history()
    {
        await using var api = await StartAsync(postgres);
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");

        using var list = await api.SendAsync(HttpMethod.Get, "/api/cash-registers", Hanna);

        var item = (await DataAsync(list)).GetProperty("items").EnumerateArray().Single();
        item.GetProperty("sealed").GetBoolean().ShouldBeFalse();
        item.GetProperty("kind").GetString().ShouldBe("register");
        (await HistoryAsync(api, StoreA)).ShouldBe(["recorded"]);
    }

    [Fact]
    public async Task The_name_is_unique_within_a_store_in_any_case_but_not_across_stores()
    {
        await using var api = await StartAsync(postgres);
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");

        using var same = await CreateRawAsync(api, Hanna, new { storeId = StoreA, name = "Kasse 1", kind = "register" });
        using var lower = await CreateRawAsync(api, Hanna, new { storeId = StoreA, name = "kasse 1", kind = "register" });
        using var asKeyBox = await CreateRawAsync(api, Hanna, new { storeId = StoreA, name = "KASSE 1", kind = "keybox" });

        same.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        lower.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        asKeyBox.StatusCode.ShouldBe(HttpStatusCode.Conflict); // the name is for registers and key box together
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreB, "Kasse 1");
    }

    [Fact]
    public async Task A_store_has_at_most_one_active_key_box_but_any_number_of_registers()
    {
        await using var api = await StartAsync(postgres);
        var first = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Schlüssel 1", "keybox");

        using var second = await CreateRawAsync(api, Hanna, new { storeId = StoreA, name = "Schlüssel 2", kind = "keybox" });
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreB, "Schlüssel 1", "keybox"); // another store is fine
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");

        // once the first is deactivated a new one can be created, and the first cannot come back while the new one is there
        (await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, first, new { active = false })).Dispose();
        var replacement = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Schlüssel 2", "keybox");
        using var back = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, first, new { active = true });
        back.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        replacement.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("", "register", "name")]
    [InlineData("   ", "register", "name")]
    [InlineData("Kasse 1", "", "kind")]
    [InlineData("Kasse 1", "drawer", "kind")]
    public async Task A_missing_name_or_a_wrong_kind_is_422_on_that_field(string name, string kind, string field)
    {
        await using var api = await StartAsync(postgres);

        using var response = await CreateRawAsync(api, Hanna, new { storeId = StoreA, name, kind });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorAsync(response)).GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldContain(field);
    }

    [Fact]
    public async Task Without_a_store_the_entry_is_refused_and_a_closed_or_unknown_store_too()
    {
        await using var api = await StartAsync(postgres);

        using var none = await CreateRawAsync(api, Hanna, new { name = "Kasse 1", kind = "register" });
        using var closed = await CreateRawAsync(api, Hanna, new { storeId = StoreD, name = "Kasse 1", kind = "register" });
        using var unknown = await CreateRawAsync(api, Hanna, new { storeId = Guid.NewGuid(), name = "Kasse 1", kind = "register" });

        none.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorAsync(none)).GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("storeId");
        closed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ renaming and deactivating

    [Fact]
    public async Task Renaming_changes_the_name_keeps_the_kind_and_the_seal_and_is_recorded_in_the_history()
    {
        await using var api = await StartAsync(postgres);
        var id = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");
        (await CashRegisterTestHelpers.SealAsync(api, id, Hanna)).Dispose();

        using var rename = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "  Kasse eins  " });

        rename.StatusCode.ShouldBe(HttpStatusCode.OK, await rename.Content.ReadAsStringAsync());
        var dto = await DataAsync(rename);
        dto.GetProperty("name").GetString().ShouldBe("Kasse eins");
        dto.GetProperty("kind").GetString().ShouldBe("register");
        using var list = await api.SendAsync(HttpMethod.Get, "/api/cash-registers", Hanna);
        (await DataAsync(list)).GetProperty("items").EnumerateArray().Single().GetProperty("sealed").GetBoolean().ShouldBeTrue();
        (await HistoryAsync(api, StoreA)).ShouldBe(["changed", "sealed", "recorded"]);
    }

    [Fact]
    public async Task Renaming_to_a_name_of_the_store_is_409_but_keeping_the_own_name_is_fine()
    {
        await using var api = await StartAsync(postgres);
        var id = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");

        using var clash = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "KASSE 2" });
        using var same = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "Kasse 1" });
        using var nothing = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { });
        using var blank = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = " " });

        clash.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        same.StatusCode.ShouldBe(HttpStatusCode.OK);
        nothing.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        blank.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await HistoryAsync(api, StoreA)).ShouldBe(["recorded", "recorded"]); // the unchanged name left no entry
    }

    [Fact]
    public async Task A_deactivated_register_leaves_the_cash_register_list_cannot_be_sealed_and_can_be_activated_again()
    {
        await using var api = await StartAsync(postgres);
        var id = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 2");

        using var off = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { active = false });

        off.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DataAsync(off)).GetProperty("active").GetBoolean().ShouldBeFalse();
        using var list = await api.SendAsync(HttpMethod.Get, "/api/cash-registers", Hanna);
        (await DataAsync(list)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ShouldBe(["Kasse 2"]);
        using var seal = await CashRegisterTestHelpers.SealAsync(api, id, Hanna);
        seal.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var admin = await ListAsync(api, Hanna); // the administration still sees it, marked inactive
        admin.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == id).GetProperty("active").GetBoolean().ShouldBeFalse();

        using var on = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { active = true });
        on.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var sealAgain = await CashRegisterTestHelpers.SealAsync(api, id, Hanna);
        sealAgain.StatusCode.ShouldBe(HttpStatusCode.OK, await sealAgain.Content.ReadAsStringAsync());
        (await HistoryAsync(api, StoreA)).Count(k => k == "deleted").ShouldBe(1); // deactivating reads "deaktiviert" in the history
        (await HistoryAsync(api, StoreA)).ShouldContain("sealed");
    }

    [Fact]
    public async Task There_is_no_way_to_delete_an_entry()
    {
        await using var api = await StartAsync(postgres);
        var id = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");

        using var storeDelete = await api.SendAsync(HttpMethod.Delete, $"/api/store-registers/{id}", Hanna);
        using var oldDelete = await api.SendAsync(HttpMethod.Delete, $"/api/cash-registers/{id}", Hanna);
        using var oldCreate = await api.SendAsync(HttpMethod.Post, "/api/cash-registers", Hanna, new { storeId = StoreA, name = "Kasse 9" });

        new[] { storeDelete, oldDelete, oldCreate }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound || r.StatusCode == HttpStatusCode.MethodNotAllowed);
        (await ListAsync(api, Hanna)).GetProperty("items").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task An_unknown_entry_is_404()
    {
        await using var api = await StartAsync(postgres);

        using var response = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, Guid.NewGuid(), new { name = "X" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ rights and reach

    [Fact]
    public async Task Without_signing_in_there_is_401_and_without_the_privilege_403_everywhere()
    {
        await using var api = await StartAsync(postgres);
        var id = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");

        using var listAnonymous = await api.SendAsync(HttpMethod.Get, "/api/store-registers", null);
        using var createAnonymous = await CreateRawAsync(api, null, new { storeId = StoreA, name = "X", kind = "register" });
        using var updateAnonymous = await api.SendAsync(HttpMethod.Put, $"/api/store-registers/{id}", null, new { name = "X" });
        using var list = await api.SendAsync(HttpMethod.Get, "/api/store-registers", Ben);
        using var create = await CreateRawAsync(api, Ben, new { storeId = StoreA, name = "X", kind = "register" });
        using var update = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { name = "X" }, Ben);

        new[] { listAnonymous, createAnonymous, updateAnonymous }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Unauthorized);
        new[] { list, create, update }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Other_cash_register_privileges_do_not_allow_managing_the_entries()
    {
        await using var api = await StartAsync(postgres);
        var id = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse 1");
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.CashRegisterRead), TestGrant.Everywhere(PortalPrivileges.CashRegisterRecord));

        using var create = await CreateRawAsync(api, Erika, new { storeId = StoreA, name = "X", kind = "register" });
        using var update = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, id, new { active = false }, Erika);

        create.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        update.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task With_a_privilege_for_store_A_only_store_A_can_be_listed_created_for_and_changed()
    {
        await using var api = await StartAsync(postgres);
        var own = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse A");
        var foreign = await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreB, "Kasse B");
        api.Grant(Erika, new TestGrant(PortalPrivileges.StoreRegisterManage, StoreIds: [StoreA]));

        var data = await ListAsync(api, Erika);
        data.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([StoreA]);
        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ShouldBe(["Kasse A"]);

        var created = await CashRegisterTestHelpers.CreateStoreRegisterAsync(api, StoreA, "Kasse A2", person: Erika);
        created.GetProperty("storeId").GetGuid().ShouldBe(StoreA);
        using var createForeign = await CreateRawAsync(api, Erika, new { storeId = StoreB, name = "Neu", kind = "register" });
        using var renameForeign = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, foreign, new { name = "X" }, Erika);
        using var deactivateForeign = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, foreign, new { active = false }, Erika);
        using var renameOwn = await CashRegisterTestHelpers.UpdateStoreRegisterAsync(api, own, new { name = "Kasse A neu" }, Erika);

        createForeign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        renameForeign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        deactivateForeign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        renameOwn.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await HistoryAsync(api, StoreB)).ShouldBe(["recorded"]); // nothing was changed there
    }

    [Fact]
    public async Task The_list_can_be_limited_to_one_store()
    {
        await using var api = await StartAsync(postgres);
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreA, "Kasse A");
        await CashRegisterTestHelpers.CreateRegisterIdAsync(api, StoreB, "Kasse B");

        var data = await ListAsync(api, Hanna, $"?storeId={StoreB}");

        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ShouldBe(["Kasse B"]);
    }
}
