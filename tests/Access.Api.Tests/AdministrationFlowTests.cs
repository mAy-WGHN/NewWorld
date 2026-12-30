using System.Net;
using Access.Api;
using Access.Contracts;
using Access.Core.Acl;
using Access.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Access.Api.Tests.AccessApi;

namespace Access.Api.Tests;

/// <summary>Positive paths of every endpoint, the protection rules through the API and the published events.</summary>
public sealed class AdministrationFlowTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static Func<HttpRequestMessage, HttpRequestMessage> As(Guid person) => r => r.AsUser(person);

    [Fact]
    public async Task Bootstrap_administrator_has_everything_and_sees_it_in_me_privileges()
    {
        await using var api = await StartAsync(postgres);

        var me = await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Admin));

        me.Roles.ShouldContain(Role.AdministratorName);
        me.Privileges.ShouldContain(p => p.Key == AccessPrivileges.AssignmentCreate && p.Unrestricted);
    }

    [Fact]
    public async Task Me_privileges_say_who_is_signed_in_by_name_and_personnel_number()
    {
        await using var api = await StartAsync(postgres);

        var erika = await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Erika));
        var admin = await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Admin));

        (erika.Name, erika.PersonnelNumber).ShouldBe(("Erika Mustermann", "10042"));
        (admin.Name, admin.PersonnelNumber).ShouldBe(("Admin", AdminPersonnelNumber));
    }

    [Fact]
    public async Task Me_privileges_have_no_name_for_a_person_the_copy_does_not_know()
    {
        await using var api = await StartAsync(postgres);

        var stranger = await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Guid.NewGuid()));

        (stranger.Name, stranger.PersonnelNumber).ShouldBe((null, null));
        stranger.Privileges.ShouldBeEmpty();
    }

    [Fact]
    public async Task Store_manager_role_is_built_assigned_and_takes_effect_with_reach_and_event()
    {
        await using var api = await StartAsync(postgres);
        await api.RegisterWorkforceCatalogAsync();

        (await api.GetAsync<List<CatalogEntryDto>>("/api/catalog", As(Admin))).ShouldContain(c => c.Key == "absence:approve" && c.Owner == "workforce");
        var roleId = await api.CreateAsync("/api/roles", new CreateRoleRequest("Filialleitung", ["absence:read", "absence:approve", "access:assignment:create"]), As(Admin));
        (await api.GetAsync<List<RoleDto>>("/api/roles", As(Admin))).ShouldContain(r => r.Id == roleId);
        var assignmentId = await api.CreateAsync($"/api/people/{Max}/assignments", new CreateAssignmentRequest(roleId, false, [], true, null, null), As(Admin));

        var max = await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Max));
        var approve = max.Privileges.Single(p => p.Key == "absence:approve");
        approve.StoreIds.ShouldBe([F017]);
        approve.EmployeeIds.ShouldBe(new[] { Erika, Max }.Order().ToList());
        (await api.GetAsync<List<AssignmentDto>>($"/api/people/{Max}/assignments", As(Admin))).ShouldContain(a => a.Id == assignmentId);

        await using var scope = api.Services.CreateAsyncScope();
        var outbox = await scope.ServiceProvider.GetRequiredService<AccessDbContext>().Set<OutboxMessage>()
            .Where(m => m.MessageType == nameof(PermissionsChanged)).ToListAsync();
        outbox.Select(m => MessageJson.Deserialize<PermissionsChanged>(m.Payload)).Where(p => p.EmployeeId == Max)
            .MaxBy(p => p.Version)!.Privileges.ShouldContain(p => p.Key == "absence:approve");

        (await api.SendAsync(HttpMethod.Delete, $"/api/assignments/{assignmentId}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Max))).Privileges.ShouldNotContain(p => p.Key == "absence:approve");
    }

    [Fact]
    public async Task Store_manager_cannot_escalate_or_reach_beyond_his_store()
    {
        await using var api = await StartAsync(postgres);
        await api.RegisterWorkforceCatalogAsync();
        var managerRole = await api.CreateAsync("/api/roles", new CreateRoleRequest("Filialleitung", ["absence:read", "access:assignment:create"]), As(Admin));
        var hrRole = await api.CreateAsync("/api/roles", new CreateRoleRequest("HR", ["absence:*"]), As(Admin));
        await api.CreateAsync($"/api/people/{Max}/assignments", new CreateAssignmentRequest(managerRole, false, [], true, null, null), As(Admin));

        var escalation = await api.SendAsync(HttpMethod.Post, $"/api/people/{Erika}/assignments", As(Max), new CreateAssignmentRequest(hrRole, false, [], true, null, null));
        var otherStore = await api.SendAsync(HttpMethod.Post, $"/api/people/{Tom}/assignments", As(Max), new CreateAssignmentRequest(managerRole, false, [], true, null, null));
        var allowed = await api.SendAsync(HttpMethod.Post, $"/api/people/{Erika}/assignments", As(Max), new CreateAssignmentRequest(managerRole, false, [], true, null, null));

        escalation.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await escalation.Content.ReadAsStringAsync()).ShouldContain(nameof(GuardReason.NoEscalation));
        otherStore.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await otherStore.Content.ReadAsStringAsync()).ShouldContain(nameof(GuardReason.NotInReach));
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Last_administrator_cannot_be_removed()
    {
        await using var api = await StartAsync(postgres);
        var own = (await api.GetAsync<List<AssignmentDto>>($"/api/people/{Admin}/assignments", As(Admin))).Single();

        using var response = await api.SendAsync(HttpMethod.Delete, $"/api/assignments/{own.Id}", As(Admin));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).ShouldContain(nameof(GuardReason.LastAdministrator));
    }

    [Fact]
    public async Task Two_administrators_cannot_remove_each_other_at_the_same_time()
    {
        await using var api = await StartAsync(postgres);
        var administrator = Guid.Parse("a0000000-0000-0000-0000-000000000001");
        var erikas = await api.CreateAsync($"/api/people/{Erika}/assignments", new CreateAssignmentRequest(administrator, true, [], false, null, null), As(Admin));
        var admins = (await api.GetAsync<List<AssignmentDto>>($"/api/people/{Admin}/assignments", As(Admin))).Single(a => a.RoleId == administrator).Id;
        await using var held = await HeldLock.AcquireAsync(api.ConnectionString, 0x4163636573735243); // the recalculation lock of Access

        var first = api.SendAsync(HttpMethod.Delete, $"/api/assignments/{erikas}", As(Admin));
        await held.WaitForQueueAsync(1);
        var second = api.SendAsync(HttpMethod.Delete, $"/api/assignments/{admins}", As(Erika));
        await held.WaitForQueueAsync(2);
        await held.ReleaseAsync();

        using var removed = await first;
        using var refused = await second;
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync<List<AssignmentDto>>($"/api/people/{Admin}/assignments", As(Admin))).ShouldContain(a => a.Id == admins);
    }

    [Fact]
    public async Task Roles_scopes_and_custom_privileges_can_be_maintained()
    {
        await using var api = await StartAsync(postgres);
        await api.RegisterWorkforceCatalogAsync();

        var roleId = await api.CreateAsync("/api/roles", new CreateRoleRequest("Leser", ["absence:read"]), As(Admin));
        (await api.SendAsync(HttpMethod.Put, $"/api/roles/{roleId}", As(Admin), new UpdateRoleRequest(["absence:read", "absence:read-reason"]))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.SendAsync(HttpMethod.Post, "/api/roles", As(Admin), new CreateRoleRequest("leser", []))).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await api.SendAsync(HttpMethod.Put, $"/api/roles/{roleId}", As(Admin), new UpdateRoleRequest(["report:read"]))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await api.SendAsync(HttpMethod.Delete, $"/api/roles/{roleId}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.SendAsync(HttpMethod.Delete, $"/api/roles/{Role.AdministratorId}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var scopeId = await api.CreateAsync("/api/scopes", new CreateScopeRequest("Bezirk Süd", [F017]), As(Admin));
        (await api.SendAsync(HttpMethod.Put, $"/api/scopes/{scopeId}", As(Admin), new UpdateScopeRequest([F017, F018]))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.GetAsync<List<ScopeDto>>("/api/scopes", As(Admin))).Single().StoreIds.Order().ShouldBe(new[] { F017, F018 }.Order());
        (await api.SendAsync(HttpMethod.Delete, $"/api/scopes/{scopeId}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await api.SendAsync(HttpMethod.Post, "/api/custom-privileges", As(Admin), new CreateCustomPrivilegeRequest("revision:instruct", true, "  Prüfanweisungen an Filialen erteilen.  "))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.GetAsync<List<CatalogEntryDto>>("/api/catalog", As(Admin))).ShouldContain(c => c.Key == "revision:instruct" && c.Owner == "custom" && c.Description == "Prüfanweisungen an Filialen erteilen.");
        (await api.SendAsync(HttpMethod.Delete, "/api/custom-privileges/revision:instruct", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task The_catalogue_carries_a_description_for_every_privilege_registered_with_one_and_for_access_itself()
    {
        await using var api = await StartAsync(postgres);
        await api.RegisterWorkforceCatalogAsync();

        var catalog = await api.GetAsync<List<CatalogEntryDto>>("/api/catalog", As(Admin));

        catalog.Single(c => c.Key == "absence:read").Description.ShouldBe("Abwesenheiten ansehen.");
        catalog.Single(c => c.Key == "absence:approve").Description.ShouldBeEmpty(); // an application that does not send one leaves it empty
        catalog.Where(c => c.Owner == "access").ShouldAllBe(c => c.Description.Length > 0);
    }

    [Fact]
    public async Task After_the_exit_a_person_keeps_only_what_HR_gave_the_role_for_former_employees()
    {
        await using var api = await StartAsync(postgres);
        await api.RegisterWorkforceCatalogAsync();
        await api.ReceiveAsync(Erika, "10042", "Erika Mustermann", F017, new DateOnly(2026, 1, 1)); // left long ago

        // The role exists, is built in and cannot be deleted; without privileges a former employee has nothing.
        var role = (await api.GetAsync<List<RoleDto>>("/api/roles", As(Admin))).Single(r => r.Name == Role.FormerEmployeeName);
        role.BuiltIn.ShouldBeTrue();
        role.Privileges.ShouldBeEmpty();
        (await api.SendAsync(HttpMethod.Delete, $"/api/roles/{role.Id}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Erika))).Privileges.ShouldBeEmpty();

        // HR (here the administrator) lets former employees reach only the one privilege of the payroll.
        (await api.SendAsync(HttpMethod.Put, $"/api/roles/{role.Id}", As(Admin), new UpdateRoleRequest(["absence:read-own"]))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var erika = await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Erika));
        erika.Privileges.Select(p => p.Key).ShouldBe(["absence:read-own"]);
        erika.Roles.ShouldBe([Role.FormerEmployeeName]);
        // Somebody who is still employed is not affected: the former employee role is not added for them.
        (await api.GetAsync<MyPrivilegesDto>("/api/me/privileges", As(Max))).Roles.ShouldNotContain(Role.FormerEmployeeName);
    }

    [Fact]
    public async Task The_main_store_is_maintained_in_access_wins_over_bc_and_is_published()
    {
        await using var api = await StartAsync(postgres);
        await api.ReceiveStoreAsync(F017, "0017", "Filiale 17");
        await api.ReceiveStoreAsync(F018, "0018", "Filiale 18");
        var url = $"/api/people/{Erika}/main-store";

        var initial = await api.GetAsync<MainStoreDto>(url, As(Admin));
        (initial.EffectiveStoreId, initial.OverrideStoreId, initial.SuggestedStoreId).ShouldBe((F017, null, F017));

        (await api.SendAsync(HttpMethod.Put, url, As(Admin), new SetMainStoreRequest(F018))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var set = await api.GetAsync<MainStoreDto>(url, As(Admin));
        (set.EffectiveStoreId, set.OverrideStoreId, set.SuggestedStoreId).ShouldBe((F018, F018, F017));
        (await LatestPermissionsAsync(api, Erika)).MainStoreId.ShouldBe(F018);

        // A new BC value is only the suggestion: what is maintained here stays.
        await api.ReceiveAsync(Erika, "10042", "Erika Mustermann", F017);
        (await api.GetAsync<MainStoreDto>(url, As(Admin))).EffectiveStoreId.ShouldBe(F018);

        (await api.SendAsync(HttpMethod.Delete, url, As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var removed = await api.GetAsync<MainStoreDto>(url, As(Admin));
        (removed.EffectiveStoreId, removed.OverrideStoreId).ShouldBe((F017, null));
        (await LatestPermissionsAsync(api, Erika)).MainStoreId.ShouldBe(F017);
    }

    [Fact]
    public async Task A_person_without_a_bc_suggestion_gets_a_main_store_from_access()
    {
        await using var api = await StartAsync(postgres);
        await api.ReceiveStoreAsync(F018, "0018", "Filiale 18");
        await api.ReceiveAsync(Tom, "10002", "Tom Tester", null); // BC has no "Vorgabefiliale"

        (await api.GetAsync<MainStoreDto>($"/api/people/{Tom}/main-store", As(Admin))).EffectiveStoreId.ShouldBeNull();
        (await api.SendAsync(HttpMethod.Put, $"/api/people/{Tom}/main-store", As(Admin), new SetMainStoreRequest(F018))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await LatestPermissionsAsync(api, Tom)).MainStoreId.ShouldBe(F018);
    }

    [Fact]
    public async Task The_main_store_endpoints_check_privilege_store_and_person()
    {
        await using var api = await StartAsync(postgres);
        await api.ReceiveStoreAsync(F017, "0017", "Filiale 17");
        await api.ReceiveStoreAsync(F018, "0018", "Filiale 18", isActive: false);
        var url = $"/api/people/{Erika}/main-store";

        foreach (var person in new[] { Erika, Max })
        {
            (await api.SendAsync(HttpMethod.Put, url, As(person), new SetMainStoreRequest(F017))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await api.SendAsync(HttpMethod.Delete, url, As(person))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await api.SendAsync(HttpMethod.Get, url, As(person))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        (await api.SendAsync(HttpMethod.Put, url, As(Admin), new SetMainStoreRequest(F018))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity); // inactive store
        (await api.SendAsync(HttpMethod.Put, url, As(Admin), new SetMainStoreRequest(Guid.NewGuid()))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity); // unknown store
        (await api.SendAsync(HttpMethod.Put, $"/api/people/{Guid.NewGuid()}/main-store", As(Admin), new SetMainStoreRequest(F017))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await api.SendAsync(HttpMethod.Get, url, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<PermissionsChanged> LatestPermissionsAsync(AccessApi api, Guid employeeId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var outbox = await scope.ServiceProvider.GetRequiredService<AccessDbContext>().Set<OutboxMessage>()
            .Where(m => m.MessageType == nameof(PermissionsChanged)).ToListAsync();
        return outbox.Select(m => MessageJson.Deserialize<PermissionsChanged>(m.Payload)).Where(p => p.EmployeeId == employeeId).MaxBy(p => p.Version)!;
    }

    [Fact]
    public async Task Responsibility_per_topic_is_maintained_and_published()
    {
        await using var api = await StartAsync(postgres);

        var id = await api.CreateAsync("/api/responsibilities",
            new CreateResponsibilityRequest("absence.approval", Max, new ResponsibilityTargetDto("store", F017), null, null), As(Admin));
        var erika = await api.GetAsync<List<TopicResponsibilityDto>>($"/api/people/{Erika}/responsibilities", As(Admin));

        erika.ShouldHaveSingleItem().ResponsibleEmployeeIds.ShouldBe([Max]);
        var states = await api.GetAsync<List<ResponsibilityStateDto>>("/internal/responsibilities", r => r.AsService(AccessRoles.PermissionsRead));
        states.Single(s => s.EmployeeId == Erika).Responsibilities.ShouldHaveSingleItem().Topic.ShouldBe("absence.approval");
        (await api.SendAsync(HttpMethod.Post, "/api/responsibilities", As(Admin),
            new CreateResponsibilityRequest("Absence Approval", Max, new ResponsibilityTargetDto("store", F017), null, null))).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        (await api.SendAsync(HttpMethod.Delete, $"/api/responsibilities/{id}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.GetAsync<List<TopicResponsibilityDto>>($"/api/people/{Erika}/responsibilities", As(Admin))).ShouldBeEmpty();
    }

    [Fact]
    public async Task Responsibilities_are_listed_with_ids_filtered_and_only_within_the_reach_of_the_caller()
    {
        await using var api = await StartAsync(postgres);
        var past = new DateTimeOffset(2000, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var inA = await api.CreateAsync("/api/responsibilities", new CreateResponsibilityRequest("absence.approval", Max, new ResponsibilityTargetDto("store", F017), null, null), As(Admin));
        var inB = await api.CreateAsync("/api/responsibilities", new CreateResponsibilityRequest("absence.approval", Tom, new ResponsibilityTargetDto("store", F018), null, null), As(Admin));
        var everyone = await api.CreateAsync("/api/responsibilities", new CreateResponsibilityRequest("schedule.adjustment", Tom, new ResponsibilityTargetDto("everyone"), null, null), As(Admin));
        var ended = await api.CreateAsync("/api/responsibilities", new CreateResponsibilityRequest("absence.approval", Erika, new ResponsibilityTargetDto("employee", Tom), past.AddDays(-1), past), As(Admin));

        var all = await api.GetAsync<List<ResponsibilityDto>>("/api/responsibilities", As(Admin));
        all.Select(r => r.Id).ShouldBe([inA, inB, everyone], ignoreOrder: true);
        all.Single(r => r.Id == inA).ShouldBe(new ResponsibilityDto(inA, "absence.approval", Max, new ResponsibilityTargetDto("store", F017), null, null));
        all.Single(r => r.Id == everyone).Target.Kind.ShouldBe("everyone");

        (await api.GetAsync<List<ResponsibilityDto>>("/api/responsibilities?topic=schedule.adjustment", As(Admin))).Select(r => r.Id).ShouldBe([everyone]);
        (await api.GetAsync<List<ResponsibilityDto>>($"/api/responsibilities?responsibleEmployeeId={Tom}", As(Admin))).Select(r => r.Id).ShouldBe([inB, everyone], ignoreOrder: true);
        (await api.GetAsync<List<ResponsibilityDto>>("/api/responsibilities?includeEnded=true", As(Admin))).Select(r => r.Id).ShouldContain(ended);

        // A store manager sees what concerns his store, not another store and not "everybody" (that needs unrestricted reach).
        var role = await api.CreateAsync("/api/roles", new CreateRoleRequest("Filialleitung", ["access:responsibility:read"]), As(Admin));
        await api.CreateAsync($"/api/people/{Max}/assignments", new CreateAssignmentRequest(role, false, [], true, null, null), As(Admin));
        (await api.GetAsync<List<ResponsibilityDto>>("/api/responsibilities", As(Max))).Select(r => r.Id).ShouldBe([inA]);
    }

    [Fact]
    public async Task A_responsibility_for_everybody_reaches_everyone_and_only_unrestricted_reach_may_set_it()
    {
        await using var api = await StartAsync(postgres);

        var id = await api.CreateAsync("/api/responsibilities",
            new CreateResponsibilityRequest("absence.approval", Max, new ResponsibilityTargetDto("everyone"), null, null), As(Admin));

        foreach (var person in new[] { Erika, Tom })
        {
            (await api.GetAsync<List<TopicResponsibilityDto>>($"/api/people/{person}/responsibilities", As(Admin)))
                .ShouldHaveSingleItem().ResponsibleEmployeeIds.ShouldBe([Max]);
        }

        (await api.GetAsync<List<TopicResponsibilityDto>>($"/api/people/{Max}/responsibilities", As(Admin))).ShouldBeEmpty();
        var states = await api.GetAsync<List<ResponsibilityStateDto>>("/internal/responsibilities", r => r.AsService(AccessRoles.PermissionsRead));
        states.Single(s => s.EmployeeId == Tom).Responsibilities.ShouldHaveSingleItem().Topic.ShouldBe("absence.approval");

        (await api.SendAsync(HttpMethod.Post, "/api/responsibilities", As(Max),
            new CreateResponsibilityRequest("absence.approval", Tom, new ResponsibilityTargetDto("everyone"), null, null))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Delete, $"/api/responsibilities/{id}", As(Max))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await api.SendAsync(HttpMethod.Delete, $"/api/responsibilities/{id}", As(Admin))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.GetAsync<List<TopicResponsibilityDto>>($"/api/people/{Erika}/responsibilities", As(Admin))).ShouldBeEmpty();
    }

    [Fact]
    public async Task Services_can_rebuild_their_copy_from_the_complete_current_state()
    {
        await using var api = await StartAsync(postgres);

        var states = await api.GetAsync<List<PermissionStateDto>>("/internal/permissions", r => r.AsService(AccessRoles.PermissionsRead));

        states.Select(s => s.EmployeeId).ShouldBe(new[] { Admin, Erika, Max, Tom }, ignoreOrder: true);
        states.Single(s => s.EmployeeId == Admin).Privileges.ShouldContain(p => p.Key == AccessPrivileges.RoleCreate && p.Unrestricted);
        states.ShouldAllBe(s => s.Version >= 1);
    }

    [Fact]
    public async Task Catalog_keys_belong_to_exactly_one_application()
    {
        await using var api = await StartAsync(postgres);
        await api.RegisterWorkforceCatalogAsync();

        using var portal = await api.SendAsync(HttpMethod.Put, "/internal/apps/portal/catalog", r => r.AsService(AccessRoles.CatalogRegister),
            new RegisterCatalogRequest([new("absence:read", true)]));
        using var reserved = await api.SendAsync(HttpMethod.Put, "/internal/apps/access/catalog", r => r.AsService(AccessRoles.CatalogRegister),
            new RegisterCatalogRequest([new("access:role:read", false)]));

        portal.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        reserved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }
}
