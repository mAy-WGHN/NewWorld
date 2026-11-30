using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.Checklists;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The on- and offboarding lists (decision 53): templates and groups for those who maintain them, the lists of the people in reach, my tasks as a member of a
/// group or as store manager, the automatic start (off until a start date is set), moving due dates and the due notice. The clock is Friday 2026-10-23, 12:00 UTC.
/// </summary>
public sealed class ChecklistEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Entry = new(2026, 11, 2);
    private static readonly Guid Max = Guid.Parse("00000000-0000-0000-0000-0000000000c1"); // store manager of store A

    private static async Task<JsonElement> PostAsync(PortalApi api, Guid? person, string url, object? body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        using var response = await api.SendAsync(HttpMethod.Post, url, person, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return expected == HttpStatusCode.NoContent ? default : await DataAsync(response);
    }

    private static async Task<Guid> GroupAsync(PortalApi api, string name, params Guid[] members) =>
        (await PostAsync(api, Hanna, "/api/checklist/groups", new { name, memberIds = members })).GetProperty("id").GetGuid();

    private static async Task<Guid> PointAsync(PortalApi api, string kind, string title, string responsible, Guid? group, int offset) =>
        (await PostAsync(api, Hanna, "/api/checklist/templates", new { kind, title, responsible, groupId = group, dueOffsetDays = offset })).GetProperty("id").GetGuid();

    /// <summary>Erika (store A) is a new hire with an entry date; Ben is in the group "IT"; Max manages store A. The template has an IT point and a store manager point.</summary>
    private async Task<(PortalApi Api, Guid It)> StartUpAsync(bool withTemplate = true)
    {
        var api = await StartAsync(postgres);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.People.Add(new Portal.Infrastructure.Messaging.PersonRecord { EmployeeId = Max, Name = "Max Filialleiter", HomeStoreId = StoreA });
            (await db.People.SingleAsync(p => p.EmployeeId == Erika)).EntryDate = Entry;
            await db.SaveChangesAsync();
        }

        api.Grant(Max, new TestGrant(PortalPrivileges.LogbookWrite, StoreIds: [StoreA]));
        var group = await GroupAsync(api, "IT", Ben);
        if (withTemplate)
        {
            await PointAsync(api, "onboarding", "Laptop bestellen", "group", group, -7);
            await PointAsync(api, "onboarding", "Einweisung", "storemanager", null, 0);
            await PointAsync(api, "offboarding", "Geräte zurück", "group", group, 0);
        }

        return (api, group);
    }

    private static async Task<Guid> StartListAsync(PortalApi api, Guid person, string kind = "onboarding", Guid? by = null) =>
        (await PostAsync(api, by ?? Hanna, "/api/checklist/start", new { employeeId = person, kind })).GetProperty("id").GetGuid();

    private static async Task<JsonElement> TasksAsync(PortalApi api, Guid person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/checklist/my-tasks", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static async Task<List<SendNotification>> SentAsync(PortalApi api) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey.StartsWith("portal.checklist-", StringComparison.Ordinal))];

    // ------------------------------------------------------------------ templates and groups

    [Fact]
    public async Task Templates_groups_and_settings_are_for_those_who_maintain_them()
    {
        var (api, _) = await StartUpAsync(withTemplate: false);

        foreach (var url in new[] { "/api/checklist/groups", "/api/checklist/templates", "/api/checklist/settings" })
        {
            using var noRight = await api.SendAsync(HttpMethod.Get, url, Erika);
            using var anonymous = await api.SendAsync(HttpMethod.Get, url, null);
            using var allowed = await api.SendAsync(HttpMethod.Get, url, Hanna);
            noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task A_point_of_the_template_needs_its_fields_and_an_active_group()
    {
        var (api, group) = await StartUpAsync(withTemplate: false);
        using var empty = await api.SendAsync(HttpMethod.Post, "/api/checklist/templates", Hanna, new { kind = "onboarding", title = " ", responsible = "group", groupId = group, dueOffsetDays = 0 });
        using var noOffset = await api.SendAsync(HttpMethod.Post, "/api/checklist/templates", Hanna, new { kind = "onboarding", title = "x", responsible = "storemanager" });
        using var noGroup = await api.SendAsync(HttpMethod.Post, "/api/checklist/templates", Hanna, new { kind = "onboarding", title = "x", responsible = "group", dueOffsetDays = 0 });
        using var unknownGroup = await api.SendAsync(HttpMethod.Post, "/api/checklist/templates", Hanna, new { kind = "onboarding", title = "x", responsible = "group", groupId = Guid.NewGuid(), dueOffsetDays = 0 });
        using var badKind = await api.SendAsync(HttpMethod.Post, "/api/checklist/templates", Hanna, new { kind = "umzug", title = "x", responsible = "storemanager", dueOffsetDays = 0 });

        foreach (var response in new[] { empty, noOffset, noGroup, unknownGroup, badKind })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }
    }

    [Fact]
    public async Task Points_are_added_in_order_changed_and_taken_out()
    {
        var (api, group) = await StartUpAsync(withTemplate: false);
        var first = await PointAsync(api, "onboarding", "Eins", "group", group, -7);
        await PointAsync(api, "onboarding", "Zwei", "storemanager", null, 0);

        using var changed = await api.SendAsync(HttpMethod.Put, $"/api/checklist/templates/{first}", Hanna, new { kind = "onboarding", title = "Eins neu", responsible = "group", groupId = group, dueOffsetDays = -3 });
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var list = await api.SendAsync(HttpMethod.Get, "/api/checklist/templates", Hanna);
        var items = (await DataAsync(list)).EnumerateArray().ToList();
        items.Select(i => i.GetProperty("title").GetString()).ShouldBe(["Eins neu", "Zwei"]);
        items[0].GetProperty("groupName").GetString().ShouldBe("IT");
        items[1].GetProperty("position").GetInt32().ShouldBe(1);

        using var delete = await api.SendAsync(HttpMethod.Delete, $"/api/checklist/templates/{first}", Hanna);
        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var gone = await api.SendAsync(HttpMethod.Put, $"/api/checklist/templates/{first}", Hanna, new { kind = "onboarding", title = "x", responsible = "storemanager", dueOffsetDays = 0 });
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_group_has_a_unique_name_and_known_members()
    {
        var (api, group) = await StartUpAsync(withTemplate: false);

        using var duplicate = await api.SendAsync(HttpMethod.Post, "/api/checklist/groups", Hanna, new { name = "it", memberIds = new List<Guid>() });
        using var unknown = await api.SendAsync(HttpMethod.Post, "/api/checklist/groups", Hanna, new { name = "HR", memberIds = new List<Guid> { Guid.NewGuid() } });
        using var noName = await api.SendAsync(HttpMethod.Post, "/api/checklist/groups", Hanna, new { name = "", memberIds = new List<Guid>() });
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        noName.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        using var changed = await api.SendAsync(HttpMethod.Put, $"/api/checklist/groups/{group}", Hanna, new { name = "IT", isActive = true, memberIds = new List<Guid> { Ben, Revisor } });
        (await DataAsync(changed)).GetProperty("members").GetArrayLength().ShouldBe(2);
        using var back = await api.SendAsync(HttpMethod.Put, $"/api/checklist/groups/{group}", Hanna, new { name = "IT", isActive = true, memberIds = new List<Guid> { Revisor } });
        (await DataAsync(back)).GetProperty("members").EnumerateArray().Single().GetProperty("id").GetGuid().ShouldBe(Revisor);
    }

    // ------------------------------------------------------------------ groups that follow a role

    private static async Task HasRolesAsync(PortalApi api, Guid person, long version, params string[] roles) =>
        await api.DeliverAsync(new Access.Contracts.PermissionsChanged(Guid.NewGuid(), Guid.NewGuid(), Start, person, version, [], [], [], roles, []));

    [Fact]
    public async Task The_roles_people_have_are_offered_and_a_group_can_follow_one_of_them()
    {
        var (api, _) = await StartUpAsync(withTemplate: false);
        await HasRolesAsync(api, Ben, 1, "Bezirksleitung", "Public User");
        await HasRolesAsync(api, Revisor, 1, "Bezirksleitung");
        await HasRolesAsync(api, Erika, 1, "Public User");

        using var roles = await api.SendAsync(HttpMethod.Get, "/api/checklist/roles", Hanna);
        (await DataAsync(roles)).EnumerateArray().Select(r => (r.GetProperty("name").GetString(), r.GetProperty("members").GetInt32()))
            .ShouldBe([("Bezirksleitung", 2), ("Public User", 2)]);
        using var noRight = await api.SendAsync(HttpMethod.Get, "/api/checklist/roles", Erika);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // a group named like the role: everybody with the role belongs to it, besides the members added by hand
        var created = await PostAsync(api, Hanna, "/api/checklist/groups", new { roleName = "Bezirksleitung", memberIds = new List<Guid> { Erika } });
        created.GetProperty("name").GetString().ShouldBe("Bezirksleitung");
        created.GetProperty("roleName").GetString().ShouldBe("Bezirksleitung");
        created.GetProperty("roleMembers").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ShouldBe([Ben, Revisor], ignoreOrder: true);
        created.GetProperty("members").EnumerateArray().Single().GetProperty("id").GetGuid().ShouldBe(Erika);
    }

    [Fact]
    public async Task A_group_can_only_follow_a_role_that_somebody_has()
    {
        var (api, _) = await StartUpAsync(withTemplate: false);

        using var unknown = await api.SendAsync(HttpMethod.Post, "/api/checklist/groups", Hanna, new { name = "Revision", roleName = "Gibt es nicht", memberIds = new List<Guid>() });

        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task The_people_with_the_role_get_the_tasks_and_a_change_of_the_role_moves_them_and_older_news_is_ignored()
    {
        var (api, _) = await StartUpAsync(withTemplate: false);
        await HasRolesAsync(api, Ben, 1, "Bezirksleitung");
        var group = (await PostAsync(api, Hanna, "/api/checklist/groups", new { roleName = "Bezirksleitung", memberIds = new List<Guid>() })).GetProperty("id").GetGuid();
        await PointAsync(api, "onboarding", "Zugang einrichten", "group", group, 0);
        await StartListAsync(api, Erika);

        (await TasksAsync(api, Ben)).EnumerateArray().Single().GetProperty("title").GetString().ShouldBe("Zugang einrichten");
        (await TasksAsync(api, Revisor)).GetArrayLength().ShouldBe(0);

        await HasRolesAsync(api, Revisor, 1, "Bezirksleitung"); // a new person with the role
        await HasRolesAsync(api, Ben, 2, "Public User"); // Ben loses the role
        (await TasksAsync(api, Revisor)).GetArrayLength().ShouldBe(1);
        (await TasksAsync(api, Ben)).GetArrayLength().ShouldBe(0);

        await HasRolesAsync(api, Ben, 1, "Bezirksleitung"); // an older message does not bring it back
        (await TasksAsync(api, Ben)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_erasure_of_a_person_removes_their_roles()
    {
        var (api, _) = await StartUpAsync(withTemplate: false);
        await HasRolesAsync(api, Ben, 1, "Bezirksleitung");

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Ben));

        using var scope = api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().PersonRoles.CountAsync()).ShouldBe(0);
    }

    // ------------------------------------------------------------------ lists

    [Fact]
    public async Task A_list_started_by_hand_copies_the_template_with_due_dates_from_the_entry_date_and_tells_the_responsible()
    {
        var (api, _) = await StartUpAsync();

        var id = await StartListAsync(api, Erika);

        using var detail = await api.SendAsync(HttpMethod.Get, $"/api/checklist/{id}", Hanna);
        var data = await DataAsync(detail);
        data.GetProperty("personName").GetString().ShouldBe("Erika Mustermann");
        data.GetProperty("referenceDate").GetString().ShouldBe("2026-11-02");
        var items = data.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => (i.GetProperty("title").GetString(), i.GetProperty("dueOn").GetString(), i.GetProperty("responsibleName").GetString()))
            .ShouldBe([("Laptop bestellen", "2026-10-26", "IT"), ("Einweisung", "2026-11-02", "Filialleitung")]);
        var sent = (await SentAsync(api)).Single(n => n.TemplateKey == ChecklistNotifier.Created);
        sent.RecipientEmployeeIds.ShouldBe([Ben, Max], ignoreOrder: true);
        sent.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push]);
        sent.Data.ShouldBeEmpty();
        sent.DeepLink.ShouldBe("/tasks");
    }

    [Fact]
    public async Task Starting_needs_a_date_the_template_and_no_list_yet_and_follows_the_reach()
    {
        var (api, _) = await StartUpAsync();
        await StartListAsync(api, Erika);

        using var again = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Hanna, new { employeeId = Erika, kind = "onboarding" });
        using var noExit = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Hanna, new { employeeId = Erika, kind = "offboarding" });
        using var unknown = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Hanna, new { employeeId = Guid.NewGuid(), kind = "onboarding" });
        using var badKind = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Hanna, new { employeeId = Erika, kind = "x" });
        api.Grant(Revisor, new TestGrant(PortalPrivileges.ChecklistReadAll, StoreIds: [StoreB]));
        using var outOfReach = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Revisor, new { employeeId = Erika, kind = "offboarding" });
        using var noRight = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Erika, new { employeeId = Erika, kind = "onboarding" });
        using var anonymous = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", null, new { employeeId = Erika, kind = "onboarding" });

        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        noExit.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        badKind.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        outOfReach.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_empty_template_makes_no_list()
    {
        var (api, _) = await StartUpAsync(withTemplate: false);

        using var response = await api.SendAsync(HttpMethod.Post, "/api/checklist/start", Hanna, new { employeeId = Erika, kind = "onboarding" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task The_overview_shows_progress_and_only_the_people_in_reach()
    {
        var (api, _) = await StartUpAsync();
        var id = await StartListAsync(api, Erika);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Ben)).EntryDate = Entry;
            await db.SaveChangesAsync();
        }

        await StartListAsync(api, Ben);
        var items = (await DataAsync(await api.SendAsync(HttpMethod.Get, $"/api/checklist/{id}", Hanna))).GetProperty("items");
        await PostAsync(api, Hanna, $"/api/checklist/items/{items[0].GetProperty("id").GetGuid()}/complete", new { note = "bestellt" }, HttpStatusCode.NoContent);
        api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(new DateTimeOffset(2026, 11, 5, 10, 0, 0, TimeSpan.Zero)); // the second point is due on 2 November

        using var all = await api.SendAsync(HttpMethod.Get, "/api/checklist/overview", Hanna);
        var row = (await DataAsync(all)).EnumerateArray().Single(r => r.GetProperty("employeeId").GetGuid() == Erika);
        (row.GetProperty("done").GetInt32(), row.GetProperty("total").GetInt32(), row.GetProperty("overdue").GetInt32()).ShouldBe((1, 2, 1));

        api.Grant(Revisor, new TestGrant(PortalPrivileges.ChecklistReadAll, StoreIds: [StoreA]));
        using var scoped = await api.SendAsync(HttpMethod.Get, "/api/checklist/overview", Revisor);
        (await DataAsync(scoped)).EnumerateArray().Select(r => r.GetProperty("employeeId").GetGuid()).ShouldBe([Erika]); // Ben lives in store B
        using var detailOut = await api.SendAsync(HttpMethod.Get, $"/api/checklist/{id}", Ben);
        detailOut.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_search_finds_people_in_reach_for_those_who_see_lists_and_everybody_for_those_who_maintain_the_templates()
    {
        var (api, _) = await StartUpAsync();
        api.Grant(Revisor, new TestGrant(PortalPrivileges.ChecklistReadAll, StoreIds: [StoreA]));
        api.Grant(It, TestGrant.Everywhere(PortalPrivileges.ChecklistManageTemplates));

        async Task<List<string>> NamesAsync(Guid? person, string query)
        {
            using var response = await api.SendAsync(HttpMethod.Get, "/api/checklist/people?query=" + query, person);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return [.. (await DataAsync(response)).EnumerateArray().Select(p => p.GetProperty("name").GetString()!)];
        }

        (await NamesAsync(Revisor, "e")).ShouldBeEmpty(); // too short
        (await NamesAsync(Revisor, "Mustermann")).ShouldBe(["Erika Mustermann"]);
        (await NamesAsync(Revisor, "Beispiel")).ShouldBeEmpty(); // Ben lives in store B
        (await NamesAsync(It, "Beispiel")).ShouldBe(["Ben Beispiel"]);
        using var noRight = await api.SendAsync(HttpMethod.Get, "/api/checklist/people?query=Beispiel", Erika);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/checklist/people?query=Beispiel", null);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_overview_and_the_list_say_what_is_open_for_the_own_team_and_still_show_everything()
    {
        var (api, _) = await StartUpAsync();
        var id = await StartListAsync(api, Erika);
        api.Grant(Ben, new TestGrant(PortalPrivileges.ChecklistReadAll, StoreIds: [StoreA])); // Ben (group IT) sees the lists and the IT point is his team's

        using var asBen = await api.SendAsync(HttpMethod.Get, "/api/checklist/overview", Ben);
        var row = (await DataAsync(asBen)).EnumerateArray().Single();
        row.GetProperty("total").GetInt32().ShouldBe(2); // both points stay visible
        row.GetProperty("teamOpen").GetInt32().ShouldBe(1); // only the IT point

        using var detail = await api.SendAsync(HttpMethod.Get, $"/api/checklist/{id}", Ben);
        (await DataAsync(detail)).GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("title").GetString(), i.GetProperty("mine").GetBoolean()))
            .ShouldBe([("Laptop bestellen", true), ("Einweisung", false)]);

        // a completed point is nobody's open point any more
        var itemId = (await TasksAsync(api, Ben)).EnumerateArray().Single().GetProperty("itemId").GetGuid();
        await PostAsync(api, Ben, $"/api/checklist/items/{itemId}/complete", new { }, HttpStatusCode.NoContent);
        using var after = await api.SendAsync(HttpMethod.Get, "/api/checklist/overview", Ben);
        (await DataAsync(after)).EnumerateArray().Single().GetProperty("teamOpen").GetInt32().ShouldBe(0);
        using var asAdmin = await api.SendAsync(HttpMethod.Get, "/api/checklist/overview", Hanna);
        (await DataAsync(asAdmin)).EnumerateArray().Single().GetProperty("teamOpen").GetInt32().ShouldBe(0); // Hanna is in no group
    }

    // ------------------------------------------------------------------ tasks

    [Fact]
    public async Task A_member_of_the_group_and_the_store_manager_see_their_points_and_nobody_else()
    {
        var (api, _) = await StartUpAsync();
        await StartListAsync(api, Erika);

        var ben = (await TasksAsync(api, Ben)).EnumerateArray().Single();
        ben.GetProperty("title").GetString().ShouldBe("Laptop bestellen");
        ben.GetProperty("personName").GetString().ShouldBe("Erika Mustermann");
        ben.GetProperty("kind").GetString().ShouldBe("onboarding");
        (await TasksAsync(api, Max)).EnumerateArray().Single().GetProperty("title").GetString().ShouldBe("Einweisung");
        (await TasksAsync(api, Revisor)).GetArrayLength().ShouldBe(0);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/checklist/my-tasks", null);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_store_manager_of_another_store_does_not_see_the_point()
    {
        var (api, _) = await StartUpAsync();
        api.Grant(Max, new TestGrant(PortalPrivileges.LogbookWrite, StoreIds: [StoreB]));
        await StartListAsync(api, Erika);

        (await TasksAsync(api, Max)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Whoever_is_responsible_completes_a_point_with_a_note_and_it_leaves_the_list_of_tasks()
    {
        var (api, _) = await StartUpAsync();
        await StartListAsync(api, Erika);
        var itemId = (await TasksAsync(api, Ben)).EnumerateArray().Single().GetProperty("itemId").GetGuid();

        using var other = await api.SendAsync(HttpMethod.Post, $"/api/checklist/items/{itemId}/complete", Revisor, new { note = "x" });
        using var tooLong = await api.SendAsync(HttpMethod.Post, $"/api/checklist/items/{itemId}/complete", Ben, new { note = new string('x', 501) });
        using var unknown = await api.SendAsync(HttpMethod.Post, $"/api/checklist/items/{Guid.NewGuid()}/complete", Ben, new { note = "x" });
        other.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        tooLong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await PostAsync(api, Ben, $"/api/checklist/items/{itemId}/complete", new { note = "Bestellt, Lieferung am 30.10." }, HttpStatusCode.NoContent);

        (await TasksAsync(api, Ben)).GetArrayLength().ShouldBe(0);
        var listId = (await DataAsync(await api.SendAsync(HttpMethod.Get, "/api/checklist/overview", Hanna))).EnumerateArray().Single().GetProperty("id").GetGuid();
        var done = (await DataAsync(await api.SendAsync(HttpMethod.Get, $"/api/checklist/{listId}", Hanna))).GetProperty("items")[0];
        done.GetProperty("state").GetString().ShouldBe("done");
        done.GetProperty("note").GetString().ShouldBe("Bestellt, Lieferung am 30.10.");
        done.GetProperty("doneByName").GetString().ShouldBe("Ben Beispiel");
    }

    [Fact]
    public async Task Those_who_see_all_lists_in_reach_can_complete_and_reopen_a_point()
    {
        var (api, _) = await StartUpAsync();
        await StartListAsync(api, Erika);
        var itemId = (await TasksAsync(api, Ben)).EnumerateArray().Single().GetProperty("itemId").GetGuid();
        api.Grant(Revisor, new TestGrant(PortalPrivileges.ChecklistReadAll, StoreIds: [StoreA]));

        await PostAsync(api, Revisor, $"/api/checklist/items/{itemId}/complete", new { }, HttpStatusCode.NoContent);
        (await TasksAsync(api, Ben)).GetArrayLength().ShouldBe(0);
        using var benReopens = await api.SendAsync(HttpMethod.Post, $"/api/checklist/items/{itemId}/reopen", Ben);
        benReopens.StatusCode.ShouldBe(HttpStatusCode.Forbidden); // being responsible is not enough to take back

        await PostAsync(api, Revisor, $"/api/checklist/items/{itemId}/reopen", null, HttpStatusCode.NoContent);
        (await TasksAsync(api, Ben)).GetArrayLength().ShouldBe(1);
    }

    // ------------------------------------------------------------------ automatic

    private static ChecklistBackgroundService Background(PortalApi api) => api.Services.GetServices<IHostedService>().OfType<ChecklistBackgroundService>().Single();

    private static async Task RunAtAsync(PortalApi api, DateTimeOffset utc)
    {
        api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(utc);
        await Background(api).RunOnceAsync(CancellationToken.None);
    }

    private static async Task<int> ListCountAsync(PortalApi api)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PortalDbContext>().Checklists.CountAsync();
    }

    [Fact]
    public async Task Nothing_is_made_automatically_until_the_administration_sets_a_start_date_and_then_once_per_person()
    {
        var (api, _) = await StartUpAsync();

        await RunAtAsync(api, new(2026, 10, 24, 10, 0, 0, TimeSpan.Zero));
        (await ListCountAsync(api)).ShouldBe(0); // off

        using var tooLate = await api.SendAsync(HttpMethod.Put, "/api/checklist/settings", Hanna, new { autoFrom = "2026-11-03" });
        tooLate.StatusCode.ShouldBe(HttpStatusCode.OK);
        await RunAtAsync(api, new(2026, 10, 25, 10, 0, 0, TimeSpan.Zero));
        (await ListCountAsync(api)).ShouldBe(0); // Erika entered on 2 November, before the start date

        await api.SendAsync(HttpMethod.Put, "/api/checklist/settings", Hanna, new { autoFrom = "2026-11-01" });
        await RunAtAsync(api, new(2026, 10, 26, 10, 0, 0, TimeSpan.Zero));
        await RunAtAsync(api, new(2026, 10, 27, 10, 0, 0, TimeSpan.Zero));
        (await ListCountAsync(api)).ShouldBe(1);
        using var bad = await api.SendAsync(HttpMethod.Put, "/api/checklist/settings", Hanna, new { autoFrom = "morgen" });
        bad.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task A_person_with_an_exit_date_gets_an_offboarding_list_and_a_moved_date_moves_the_open_points()
    {
        var (api, _) = await StartUpAsync();
        await api.SendAsync(HttpMethod.Put, "/api/checklist/settings", Hanna, new { autoFrom = "2026-01-01" });
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            var erika = await db.People.SingleAsync(p => p.EmployeeId == Erika);
            erika.EntryDate = new DateOnly(2020, 1, 1);
            erika.ExitDate = new DateOnly(2026, 12, 31);
            await db.SaveChangesAsync();
        }

        await RunAtAsync(api, new(2026, 10, 24, 10, 0, 0, TimeSpan.Zero));
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.Checklists.SingleAsync()).Kind.ToString().ShouldBe("Offboarding"); // the entry date lies before the start date
            (await db.ChecklistItems.SingleAsync()).DueOn.ShouldBe(new DateOnly(2026, 12, 31));
            (await db.People.SingleAsync(p => p.EmployeeId == Erika)).ExitDate = new DateOnly(2027, 1, 15);
            await db.SaveChangesAsync();
        }

        await RunAtAsync(api, new(2026, 10, 25, 10, 0, 0, TimeSpan.Zero));

        using var check = api.Services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<PortalDbContext>().ChecklistItems.SingleAsync()).DueOn.ShouldBe(new DateOnly(2027, 1, 15));
    }

    [Fact]
    public async Task The_responsible_are_told_once_when_a_point_is_due_and_not_before_eight()
    {
        var (api, _) = await StartUpAsync();
        await StartListAsync(api, Erika);
        var before = (await SentAsync(api)).Count(n => n.TemplateKey == ChecklistNotifier.Due);
        before.ShouldBe(0);

        await RunAtAsync(api, new(2026, 10, 26, 5, 0, 0, TimeSpan.Zero)); // 07:00 local, the IT point is due that day
        (await SentAsync(api)).Count(n => n.TemplateKey == ChecklistNotifier.Due).ShouldBe(0);

        await RunAtAsync(api, new(2026, 10, 26, 7, 0, 0, TimeSpan.Zero)); // 09:00 local
        await RunAtAsync(api, new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero));
        var due = (await SentAsync(api)).Where(n => n.TemplateKey == ChecklistNotifier.Due).ToList();
        due.Count.ShouldBe(1);
        due[0].RecipientEmployeeIds.ShouldBe([Ben]);
        due[0].Data.ShouldBeEmpty();
        due[0].Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push]);

        await RunAtAsync(api, new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero)); // the second point
        (await SentAsync(api)).Where(n => n.TemplateKey == ChecklistNotifier.Due).SelectMany(n => n.RecipientEmployeeIds).ShouldBe([Ben, Max]);
    }

    [Fact]
    public async Task The_erasure_of_a_person_removes_their_lists_and_their_place_in_groups()
    {
        var (api, _) = await StartUpAsync();
        await StartListAsync(api, Erika);

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));
        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Ben));

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.Checklists.CountAsync()).ShouldBe(0);
        (await db.ChecklistItems.CountAsync()).ShouldBe(0);
        (await db.ChecklistGroupMembers.CountAsync()).ShouldBe(0);
    }
}
