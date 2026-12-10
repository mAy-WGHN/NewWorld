using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using BcIntegration.Contracts;
using Notifications.Contracts;
using Portal.Core;
using Portal.Infrastructure;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The digital key (decision 67): a store key is a record of the physical key; who holds it is shown, and the holder hands it over together with the
/// physical key, the recipient has to confirm. Hanna is the administration (<c>storeregister:manage</c>), Erika, Ben and Rita take part
/// (<c>storekey:handover-own</c>), Ingo may only read (<c>storekey:read</c>).
/// </summary>
public sealed class StoreKeyEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static async Task<PortalApi> StartWithPeopleAsync(PostgresFixture postgres)
    {
        var api = await StartAsync(postgres);
        foreach (var person in new[] { Erika, Ben, Revisor })
        {
            api.Grant(person, TestGrant.Everywhere(PortalPrivileges.StoreKeyHandoverOwn));
        }

        return api;
    }

    /// <summary>The clock of the test stands still; a minute passes between two steps so that the history has an order.</summary>
    private static void Tick(PortalApi api) => ((FakeTimeProvider)api.Services.GetRequiredService<TimeProvider>()).Advance(TimeSpan.FromMinutes(1));

    private static async Task<JsonElement> CreateKeyAsync(PortalApi api, Guid storeId, string name, Guid? holder = null, Guid? person = null)
    {
        Tick(api);
        using var response = await api.SendAsync(HttpMethod.Post, "/api/store-keys", person ?? Hanna, new { storeId, name, holderId = holder });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static async Task<Guid> KeyIdAsync(PortalApi api, Guid storeId, string name, Guid? holder = null) =>
        (await CreateKeyAsync(api, storeId, name, holder)).GetProperty("id").GetGuid();

    private static Task<HttpResponseMessage> HandOverAsync(PortalApi api, Guid keyId, Guid by, Guid to) =>
        api.SendAsync(HttpMethod.Post, $"/api/store-keys/{keyId}/handover", by, new { toEmployeeId = to });

    private static Task<HttpResponseMessage> DecideAsync(PortalApi api, Guid transferId, string action, Guid by)
    {
        Tick(api);
        return api.SendAsync(HttpMethod.Post, $"/api/store-keys/transfers/{transferId}/{action}", by);
    }

    private static async Task<Guid> RequestAsync(PortalApi api, Guid keyId, Guid by, Guid to)
    {
        Tick(api);
        using var response = await HandOverAsync(api, keyId, by, to);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await DataAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> MineAsync(PortalApi api, Guid person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-keys/mine", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static async Task<JsonElement> KeyOfAsync(PortalApi api, Guid keyId)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-keys", Hanna);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await DataAsync(response)).EnumerateArray().Single(k => k.GetProperty("id").GetGuid() == keyId);
    }

    private static async Task<List<string?>> HistoryAsync(PortalApi api, Guid keyId)
    {
        using var response = await api.SendAsync(HttpMethod.Get, $"/api/store-keys/{keyId}/history", Hanna);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return [.. (await DataAsync(response)).EnumerateArray().Select(e => e.GetProperty("status").GetString())];
    }

    private static async Task<List<SendNotification>> SentAsync(PortalApi api) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey.StartsWith("portal.store-key-", StringComparison.Ordinal))];

    // ------------------------------------------------------------------ creating (Verwalten)

    [Fact]
    public async Task A_key_is_created_for_a_store_with_a_holder_and_listed_with_the_registers_of_the_store()
    {
        await using var api = await StartWithPeopleAsync(postgres);

        var key = await CreateKeyAsync(api, StoreA, "Ladenschlüssel", Erika);
        await CashRegisterTestHelpers.CreateStoreRegisterAsync(api, StoreA, "Kasse 1");

        key.GetProperty("name").GetString().ShouldBe("Ladenschlüssel");
        key.GetProperty("active").GetBoolean().ShouldBeTrue();
        key.GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Erika);
        key.GetProperty("holder").GetProperty("name").GetString().ShouldBe("Erika Mustermann");
        using var list = await api.SendAsync(HttpMethod.Get, "/api/store-registers", Hanna);
        var data = await DataAsync(list);
        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ShouldBe(["Kasse 1"]); // keys are not registers: no seal, no count
        data.GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("name").GetString()).ShouldBe(["Ladenschlüssel"]);
        (await HistoryAsync(api, key.GetProperty("id").GetGuid())).ShouldBe(["Assigned"]);
        (await CashRegisterListAsync(api)).ShouldBe(["Kasse 1"]);
    }

    private static async Task<List<string?>> CashRegisterListAsync(PortalApi api)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/cash-registers", Hanna);
        return [.. (await DataAsync(response)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString())];
    }

    [Fact]
    public async Task A_key_without_a_holder_is_allowed_and_shown_as_nobody_holds_it()
    {
        await using var api = await StartWithPeopleAsync(postgres);

        var id = await KeyIdAsync(api, StoreA, "Ersatzschlüssel");

        (await KeyOfAsync(api, id)).GetProperty("holder").ValueKind.ShouldBe(JsonValueKind.Null);
        (await HistoryAsync(api, id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_name_of_a_key_is_unique_within_a_store_in_any_case_but_not_across_stores()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        await KeyIdAsync(api, StoreA, "Ladenschlüssel");

        using var same = await api.SendAsync(HttpMethod.Post, "/api/store-keys", Hanna, new { storeId = StoreA, name = "ladenschlüssel" });

        same.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await KeyIdAsync(api, StoreB, "Ladenschlüssel");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_missing_name_is_422_on_that_field(string name)
    {
        await using var api = await StartWithPeopleAsync(postgres);

        using var response = await api.SendAsync(HttpMethod.Post, "/api/store-keys", Hanna, new { storeId = StoreA, name });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorAsync(response)).GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldContain("name");
    }

    [Fact]
    public async Task An_unknown_person_as_holder_is_422_and_a_closed_store_too()
    {
        await using var api = await StartWithPeopleAsync(postgres);

        using var person = await api.SendAsync(HttpMethod.Post, "/api/store-keys", Hanna, new { storeId = StoreA, name = "A", holderId = Guid.NewGuid() });
        using var closed = await api.SendAsync(HttpMethod.Post, "/api/store-keys", Hanna, new { storeId = StoreD, name = "B" });

        person.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        closed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task A_key_can_be_renamed_and_deactivated_and_comes_back_with_its_holder()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);

        using var rename = await api.SendAsync(HttpMethod.Put, $"/api/store-keys/{id}", Hanna, new { name = "Hauptschlüssel" });
        using var off = await api.SendAsync(HttpMethod.Put, $"/api/store-keys/{id}", Hanna, new { active = false });

        rename.StatusCode.ShouldBe(HttpStatusCode.OK);
        off.StatusCode.ShouldBe(HttpStatusCode.OK);
        var key = await KeyOfAsync(api, id);
        key.GetProperty("name").GetString().ShouldBe("Hauptschlüssel");
        key.GetProperty("active").GetBoolean().ShouldBeFalse();
        key.GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Erika);
    }

    // ------------------------------------------------------------------ handover

    [Fact]
    public async Task The_holder_hands_the_key_over_and_it_changes_hands_only_when_the_recipient_confirms()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);

        var transfer = await RequestAsync(api, id, Erika, Ben);

        var waiting = await KeyOfAsync(api, id);
        waiting.GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Erika); // still Erika until Ben confirms
        waiting.GetProperty("pending").GetProperty("toName").GetString().ShouldBe("Ben Beispiel");
        using var accept = await DecideAsync(api, transfer, "accept", Ben);
        accept.StatusCode.ShouldBe(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        var done = await KeyOfAsync(api, id);
        done.GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Ben);
        done.GetProperty("pending").ValueKind.ShouldBe(JsonValueKind.Null);
        (await HistoryAsync(api, id)).ShouldBe(["Accepted", "Assigned"]);
    }

    [Fact]
    public async Task The_recipient_sees_the_handover_to_confirm_and_the_holder_sees_the_key_with_the_open_handover()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        await RequestAsync(api, id, Erika, Ben);

        var recipient = await MineAsync(api, Ben);
        var holder = await MineAsync(api, Erika);

        recipient.GetProperty("held").GetArrayLength().ShouldBe(0);
        var incoming = recipient.GetProperty("incoming").EnumerateArray().Single();
        incoming.GetProperty("keyName").GetString().ShouldBe("Ladenschlüssel");
        incoming.GetProperty("fromName").GetString().ShouldBe("Erika Mustermann");
        incoming.GetProperty("storeNumber").GetString().ShouldBe("017");
        var held = holder.GetProperty("held").EnumerateArray().Single();
        held.GetProperty("pending").GetProperty("toName").GetString().ShouldBe("Ben Beispiel");
        holder.GetProperty("incoming").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task After_the_confirmation_the_key_is_with_the_new_holder_in_mine()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);

        (await DecideAsync(api, transfer, "accept", Ben)).Dispose();

        (await MineAsync(api, Erika)).GetProperty("held").GetArrayLength().ShouldBe(0);
        (await MineAsync(api, Ben)).GetProperty("held").EnumerateArray().Single().GetProperty("name").GetString().ShouldBe("Ladenschlüssel");
        (await MineAsync(api, Ben)).GetProperty("incoming").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Declining_leaves_the_key_with_the_holder()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);

        using var decline = await DecideAsync(api, transfer, "decline", Ben);

        decline.StatusCode.ShouldBe(HttpStatusCode.OK);
        var key = await KeyOfAsync(api, id);
        key.GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Erika);
        key.GetProperty("pending").ValueKind.ShouldBe(JsonValueKind.Null);
        (await HistoryAsync(api, id)).ShouldBe(["Declined", "Assigned"]);
        (await MineAsync(api, Ben)).GetProperty("incoming").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_holder_can_take_a_handover_back_and_then_it_can_no_longer_be_confirmed()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);

        using var cancel = await DecideAsync(api, transfer, "cancel", Erika);
        using var late = await DecideAsync(api, transfer, "accept", Ben);

        cancel.StatusCode.ShouldBe(HttpStatusCode.OK);
        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await KeyOfAsync(api, id)).GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Erika);
        (await HistoryAsync(api, id)).ShouldBe(["Cancelled", "Assigned"]);
    }

    [Fact]
    public async Task A_confirmed_handover_cannot_be_confirmed_again_or_taken_back()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);
        (await DecideAsync(api, transfer, "accept", Ben)).Dispose();

        using var again = await DecideAsync(api, transfer, "accept", Ben);
        using var cancel = await DecideAsync(api, transfer, "cancel", Erika);

        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        cancel.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Only_the_holder_may_hand_a_key_over()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);

        using var other = await HandOverAsync(api, id, Ben, Revisor);
        using var nobody = await HandOverAsync(api, await KeyIdAsync(api, StoreA, "Ersatz"), Erika, Ben);

        other.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        nobody.StatusCode.ShouldBe(HttpStatusCode.Forbidden); // a key nobody holds cannot be handed over; the administration assigns it
    }

    [Fact]
    public async Task Only_the_recipient_confirms_or_declines_and_only_the_holder_takes_back()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);

        using var holderAccepts = await DecideAsync(api, transfer, "accept", Erika);
        using var otherAccepts = await DecideAsync(api, transfer, "accept", Revisor);
        using var otherDeclines = await DecideAsync(api, transfer, "decline", Revisor);
        using var recipientCancels = await DecideAsync(api, transfer, "cancel", Ben);
        using var otherCancels = await DecideAsync(api, transfer, "cancel", Revisor);

        // nobody involved is told it exists (404), the holder cannot confirm in place of the recipient
        holderAccepts.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        otherAccepts.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        otherDeclines.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        recipientCancels.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        otherCancels.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await KeyOfAsync(api, id)).GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Erika);
    }

    [Fact]
    public async Task A_key_cannot_be_handed_to_oneself_or_to_an_unknown_person_or_while_another_handover_waits()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);

        using var self = await HandOverAsync(api, id, Erika, Erika);
        using var unknown = await HandOverAsync(api, id, Erika, Guid.NewGuid());
        await RequestAsync(api, id, Erika, Ben);
        using var second = await HandOverAsync(api, id, Erika, Revisor);

        self.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_deactivated_key_cannot_be_handed_over_and_is_not_shown_to_its_holder()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        (await api.SendAsync(HttpMethod.Put, $"/api/store-keys/{id}", Hanna, new { active = false })).Dispose();

        using var response = await HandOverAsync(api, id, Erika, Ben);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await MineAsync(api, Erika)).GetProperty("held").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Deactivating_a_key_withdraws_its_open_handover()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);

        (await api.SendAsync(HttpMethod.Put, $"/api/store-keys/{id}", Hanna, new { active = false })).Dispose();

        using var accept = await DecideAsync(api, transfer, "accept", Ben);
        accept.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await MineAsync(api, Ben)).GetProperty("incoming").GetArrayLength().ShouldBe(0);
    }

    // ------------------------------------------------------------------ the administration assigns

    [Fact]
    public async Task The_administration_assigns_a_key_at_once_and_an_open_handover_is_withdrawn()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var transfer = await RequestAsync(api, id, Erika, Ben);

        Tick(api);
        using var assign = await api.SendAsync(HttpMethod.Post, $"/api/store-keys/{id}/assign", Hanna, new { employeeId = Revisor });

        assign.StatusCode.ShouldBe(HttpStatusCode.OK, await assign.Content.ReadAsStringAsync());
        var key = await KeyOfAsync(api, id);
        key.GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Revisor);
        key.GetProperty("pending").ValueKind.ShouldBe(JsonValueKind.Null);
        using var late = await DecideAsync(api, transfer, "accept", Ben);
        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await HistoryAsync(api, id)).ShouldBe(["Assigned", "Cancelled", "Assigned"]);
    }

    [Fact]
    public async Task Assigning_to_an_unknown_person_is_422()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel");

        using var assign = await api.SendAsync(HttpMethod.Post, $"/api/store-keys/{id}/assign", Hanna, new { employeeId = Guid.NewGuid() });

        assign.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    // ------------------------------------------------------------------ who sees what

    [Fact]
    public async Task Without_the_privilege_to_manage_the_keys_cannot_be_created_changed_or_assigned()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        api.Grant(Ingo, TestGrant.Everywhere(PortalPrivileges.StoreKeyRead));

        using var create = await api.SendAsync(HttpMethod.Post, "/api/store-keys", Ben, new { storeId = StoreA, name = "X" });
        using var update = await api.SendAsync(HttpMethod.Put, $"/api/store-keys/{id}", Ingo, new { name = "X" });
        using var assign = await api.SendAsync(HttpMethod.Post, $"/api/store-keys/{id}/assign", Erika, new { employeeId = Ben });
        using var anonymous = await api.SendAsync(HttpMethod.Post, "/api/store-keys", null, new { storeId = StoreA, name = "X" });

        create.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        update.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        assign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task With_the_privilege_for_store_A_only_keys_of_store_A_can_be_created_and_assigned()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var foreign = await KeyIdAsync(api, StoreB, "Schlüssel B");
        api.Grant(Ingo, new TestGrant(PortalPrivileges.StoreRegisterManage, StoreIds: [StoreA]));

        var own = await CreateKeyAsync(api, StoreA, "Schlüssel A", person: Ingo);
        using var createForeign = await api.SendAsync(HttpMethod.Post, "/api/store-keys", Ingo, new { storeId = StoreB, name = "Neu" });
        using var assignForeign = await api.SendAsync(HttpMethod.Post, $"/api/store-keys/{foreign}/assign", Ingo, new { employeeId = Ben });
        using var list = await api.SendAsync(HttpMethod.Get, "/api/store-registers", Ingo);

        own.GetProperty("storeId").GetGuid().ShouldBe(StoreA);
        createForeign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        assignForeign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await DataAsync(list)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("name").GetString()).ShouldBe(["Schlüssel A"]);
    }

    [Fact]
    public async Task Whoever_may_read_the_keys_sees_who_holds_them_within_the_stores_of_the_privilege()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var a = await KeyIdAsync(api, StoreA, "Schlüssel A", Erika);
        await KeyIdAsync(api, StoreB, "Schlüssel B", Ben);
        api.Grant(Ingo, new TestGrant(PortalPrivileges.StoreKeyRead, StoreIds: [StoreA]));

        using var list = await api.SendAsync(HttpMethod.Get, "/api/store-keys", Ingo);
        using var history = await api.SendAsync(HttpMethod.Get, $"/api/store-keys/{a}/history", Ingo);
        using var foreignList = await api.SendAsync(HttpMethod.Get, "/api/store-keys?storeId=" + StoreB, Ingo);
        using var noPrivilege = await api.SendAsync(HttpMethod.Get, "/api/store-keys", Ben);

        var items = (await DataAsync(list)).EnumerateArray().ToList();
        items.Select(k => k.GetProperty("name").GetString()).ShouldBe(["Schlüssel A"]);
        items[0].GetProperty("holder").GetProperty("name").GetString().ShouldBe("Erika Mustermann");
        history.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DataAsync(foreignList)).GetArrayLength().ShouldBe(0);
        noPrivilege.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_history_of_a_key_outside_the_reach_is_403_and_an_unknown_key_404()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var b = await KeyIdAsync(api, StoreB, "Schlüssel B", Ben);
        api.Grant(Ingo, new TestGrant(PortalPrivileges.StoreKeyRead, StoreIds: [StoreA]));

        using var foreign = await api.SendAsync(HttpMethod.Get, $"/api/store-keys/{b}/history", Ingo);
        using var unknown = await api.SendAsync(HttpMethod.Get, $"/api/store-keys/{Guid.NewGuid()}/history", Ingo);

        foreign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_own_keys_need_the_privilege_and_a_person_who_may_not_gets_403()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);

        using var mine = await api.SendAsync(HttpMethod.Get, "/api/store-keys/mine", Ingo);
        using var handOver = await HandOverAsync(api, id, Ingo, Ben);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/store-keys/mine", null);

        mine.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        handOver.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Everybody_sees_who_holds_the_keys_of_the_own_store_without_open_handovers()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.People.Single(p => p.EmployeeId == Erika).HomeStoreId = StoreA;
            await db.SaveChangesAsync();
        }

        await CreateKeyAsync(api, StoreA, "Ladenschlüssel", holder: Ben);
        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-keys/own-store", Erika);
        using var elsewhere = await api.SendAsync(HttpMethod.Get, "/api/store-keys/own-store", Ben);

        var keys = (await DataAsync(response)).EnumerateArray().ToList();
        keys.Count.ShouldBe(1);
        keys[0].GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Ben);
        keys[0].GetProperty("pending").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        (await DataAsync(elsewhere)).GetArrayLength().ShouldBe(0); // no main store: nothing
    }

    [Fact]
    public async Task The_administration_finds_itself_to_assign_a_key_but_others_never_do()
    {
        await using var api = await StartWithPeopleAsync(postgres);

        using var plain = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er&includeMe=true", Erika);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.StoreRegisterManage));
        using var manager = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er&includeMe=true", Erika);
        using var managerDefault = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er", Erika);

        (await DataAsync(plain)).EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ShouldNotContain(Erika);
        (await DataAsync(manager)).EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ShouldContain(Erika);
        (await DataAsync(managerDefault)).EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ShouldNotContain(Erika);
    }

    [Fact]
    public async Task The_people_to_hand_over_to_are_found_by_name_without_oneself()
    {
        await using var api = await StartWithPeopleAsync(postgres);

        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er", Erika);
        using var short1 = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=e", Erika);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DataAsync(response)).EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldNotContain("Erika Mustermann");
        (await DataAsync(short1)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_administration_without_the_handover_privilege_can_search_people_to_assign_but_others_cannot()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        api.Grant(Ingo, new TestGrant(PortalPrivileges.StoreRegisterManage, StoreIds: [StoreA]));

        using var manager = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er", Ingo);
        using var nobody = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er", Guid.NewGuid());
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=er", null);

        manager.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DataAsync(manager)).GetArrayLength().ShouldBeGreaterThan(0);
        nobody.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_people_are_found_by_personnel_number_too()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.People.Single(p => p.EmployeeId == Ben).PersonnelNumber = "10099";
            await db.SaveChangesAsync();
        }

        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=10099", Erika);

        var hit = (await DataAsync(response)).EnumerateArray().Single();
        hit.GetProperty("id").GetGuid().ShouldBe(Ben);
        hit.GetProperty("personnelNumber").GetString().ShouldBe("10099");
    }

    [Theory]
    [InlineData("Mustermann Erika")]
    [InlineData("Erika Mustermann")]
    [InlineData("mustermann, erika")]
    [InlineData("Must Eri")]
    public async Task Every_word_has_to_match_in_any_order(string query)
    {
        await using var api = await StartWithPeopleAsync(postgres);

        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-keys/people?query=" + Uri.EscapeDataString(query), Ben);

        (await DataAsync(response)).EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldBe(["Erika Mustermann"]);
    }

    // ------------------------------------------------------------------ notifications

    [Fact]
    public async Task A_handover_tells_the_recipient_and_the_decision_tells_the_former_holder_without_any_data()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);

        var transfer = await RequestAsync(api, id, Erika, Ben);
        var requested = await SentAsync(api);
        (await DecideAsync(api, transfer, "accept", Ben)).Dispose();
        var all = await SentAsync(api);

        requested.Single().TemplateKey.ShouldBe("portal.store-key-handover-requested.employee");
        requested.Single().RecipientEmployeeIds.ShouldBe([Ben]);
        all.Count.ShouldBe(2);
        var decided = all.Single(n => n.TemplateKey == "portal.store-key-handover-decided.employee");
        decided.RecipientEmployeeIds.ShouldBe([Erika]);
        all.ShouldAllBe(n => n.Data.Count == 0 && n.DeepLink == "/store-keys");
        all.ShouldAllBe(n => n.Channels.Contains(NotificationChannel.InApp) && n.Channels.Contains(NotificationChannel.Push));
    }

    [Fact]
    public async Task Declining_and_taking_back_tell_the_other_side()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var id = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var first = await RequestAsync(api, id, Erika, Ben);
        (await DecideAsync(api, first, "decline", Ben)).Dispose();
        var second = await RequestAsync(api, id, Erika, Ben);
        (await DecideAsync(api, second, "cancel", Erika)).Dispose();

        var sent = await SentAsync(api);

        sent.Where(n => n.TemplateKey == "portal.store-key-handover-requested.employee").Count().ShouldBe(2);
        sent.Where(n => n.TemplateKey == "portal.store-key-handover-decided.employee").Select(n => n.RecipientEmployeeIds.Single()).ShouldBe([Erika]);
        sent.Where(n => n.TemplateKey == "portal.store-key-handover-withdrawn.employee").Select(n => n.RecipientEmployeeIds.Single()).ShouldBe([Ben]);
    }

    // ------------------------------------------------------------------ erasure

    [Fact]
    public async Task Erasing_a_person_leaves_the_key_without_a_holder_and_no_longer_names_them()
    {
        await using var api = await StartWithPeopleAsync(postgres);
        var held = await KeyIdAsync(api, StoreA, "Ladenschlüssel", Erika);
        var other = await KeyIdAsync(api, StoreB, "Schlüssel B", Ben);
        var open = await RequestAsync(api, other, Ben, Erika);

        await api.DeliverAsync(new EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, Erika));

        (await KeyOfAsync(api, held)).GetProperty("holder").ValueKind.ShouldBe(JsonValueKind.Null);
        (await KeyOfAsync(api, other)).GetProperty("pending").ValueKind.ShouldBe(JsonValueKind.Null); // the handover to the erased person is withdrawn
        (await KeyOfAsync(api, other)).GetProperty("holder").GetProperty("id").GetGuid().ShouldBe(Ben);
        using var history = await api.SendAsync(HttpMethod.Get, $"/api/store-keys/{held}/history", Hanna);
        (await DataAsync(history)).EnumerateArray().Single().GetProperty("toName").ValueKind.ShouldBe(JsonValueKind.Null);
        open.ShouldNotBe(Guid.Empty);
    }

    private static Guid Ingo => It;
}
