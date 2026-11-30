using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Api.Reports;
using Portal.Core;
using Portal.Core.Checklists;
using Portal.Infrastructure;
using Portal.Infrastructure.Checklists;
using Portal.Infrastructure.Messaging;
using Shared.Authorization;

namespace Portal.Api.Checklists;

public sealed record ChecklistGroupMemberDto(Guid Id, string Name);

/// <summary><c>Members</c> were added by hand; <c>RoleMembers</c> belong through the role the group follows (<c>RoleName</c>).</summary>
public sealed record ChecklistGroupDto(Guid Id, string Name, bool IsActive, string? RoleName, IReadOnlyList<ChecklistGroupMemberDto> Members, IReadOnlyList<ChecklistGroupMemberDto> RoleMembers);

public sealed record SaveChecklistGroupRequest(string? Name, bool? IsActive, List<Guid>? MemberIds, string? RoleName = null);

public sealed record ChecklistRoleDto(string Name, int Members);

public sealed record ChecklistTemplateItemDto(Guid Id, string Kind, int Position, string Title, string? Description, string Responsible, Guid? GroupId, string? GroupName, int DueOffsetDays);

public sealed record SaveChecklistTemplateItemRequest(string? Kind, string? Title, string? Description, string? Responsible, Guid? GroupId, int? DueOffsetDays, int? Position);

public sealed record ChecklistSettingsDto(string? AutoFrom);

public sealed record SaveChecklistSettingsRequest(string? AutoFrom);

/// <summary><c>TeamOpen</c>: open points of the list that the signed-in person (or one of their groups, roles, as store manager) is responsible for.</summary>
public sealed record ChecklistOverviewDto(Guid Id, Guid EmployeeId, string PersonName, string Kind, DateOnly ReferenceDate, int Done, int Total, int Overdue, int TeamOpen);

public sealed record ChecklistItemDto(Guid Id, int Position, string Title, string? Description, string Responsible, string ResponsibleName, DateOnly DueOn, string State, bool Overdue, DateTimeOffset? DoneAt, string? DoneByName, string? Note, bool Mine);

public sealed record ChecklistDetailDto(Guid Id, Guid EmployeeId, string PersonName, string Kind, DateOnly ReferenceDate, IReadOnlyList<ChecklistItemDto> Items);

public sealed record MyTaskDto(Guid ItemId, Guid ChecklistId, Guid EmployeeId, string PersonName, string Kind, string Title, string? Description, DateOnly DueOn, bool Overdue);

public sealed record CompleteChecklistItemRequest(string? Note);

public sealed record ChecklistPersonDto(Guid EmployeeId, string Name, string PersonnelNumber, Guid? HomeStoreId, DateOnly? EntryDate, DateOnly? ExitDate);

public sealed record StartChecklistRequest(Guid? EmployeeId, string? Kind);

/// <summary>
/// The on- and offboarding lists (decision 53). Templates, groups and the start of the automatic lists: <c>checklist:manage-templates</c>. The lists of the
/// people in reach: <c>checklist:read-all</c> (scopable by store), which also starts lists by hand and completes or reopens points. Everybody sees (and completes)
/// the points they are responsible for as a member of a group or as store manager of the person's main store. No content of a person's file is kept in a point.
/// </summary>
public static class ChecklistEndpoints
{
    public static WebApplication MapChecklistEndpoints(this WebApplication app)
    {
        var templates = AppPolicies.Privilege(PortalPrivileges.ChecklistManageTemplates);
        var readAll = AppPolicies.Privilege(PortalPrivileges.ChecklistReadAll);

        // ------------------------------------------------------------------ groups
        app.MapGet("/api/checklist/groups", async (PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(await GroupsAsync(db, ct)))
            .RequireAuthorization(templates);

        // The roles of Access that people have (from the copies of their permissions): a group can follow one of them.
        app.MapGet("/api/checklist/roles", async (PortalDbContext db, CancellationToken ct) =>
            {
                var rows = await db.PersonRoles.AsNoTracking().ToListAsync(ct);
                return Answer.Ok(rows.SelectMany(r => r.Roles).GroupBy(r => r, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => new ChecklistRoleDto(g.Key, g.Count())));
            })
            .RequireAuthorization(templates);

        app.MapPost("/api/checklist/groups", async (SaveChecklistGroupRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var name = await ValidGroupAsync(request, null, db, ct);
                var row = new ChecklistGroupRecord { Name = name, IsActive = request.IsActive ?? true, RoleName = Clean(request.RoleName) };
                row.Members = [.. request.MemberIds!.Distinct().Select(id => new ChecklistGroupMemberRecord { GroupId = row.Id, EmployeeId = id })];
                db.ChecklistGroups.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created((await GroupsAsync(db, ct)).Single(g => g.Id == row.Id));
            })
            .RequireAuthorization(templates);

        app.MapPut("/api/checklist/groups/{id:guid}", async (Guid id, SaveChecklistGroupRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await db.ChecklistGroups.Include(g => g.Members).FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw ApiException.NotFound();
                row.Name = await ValidGroupAsync(request, id, db, ct);
                row.RoleName = Clean(request.RoleName);
                row.IsActive = request.IsActive ?? row.IsActive;
                var wanted = request.MemberIds!.Distinct().ToHashSet();
                db.ChecklistGroupMembers.RemoveRange(row.Members.Where(m => !wanted.Contains(m.EmployeeId)));
                foreach (var memberId in wanted.Where(w => row.Members.All(m => m.EmployeeId != w)))
                {
                    db.ChecklistGroupMembers.Add(new ChecklistGroupMemberRecord { GroupId = id, EmployeeId = memberId });
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok((await GroupsAsync(db, ct)).Single(g => g.Id == id));
            })
            .RequireAuthorization(templates);

        // ------------------------------------------------------------------ template
        app.MapGet("/api/checklist/templates", async (PortalDbContext db, CancellationToken ct) =>
            {
                var groups = await db.ChecklistGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct);
                var items = await db.ChecklistTemplateItems.AsNoTracking().OrderBy(i => i.Kind).ThenBy(i => i.Position).ThenBy(i => i.Id).ToListAsync(ct);
                return Answer.Ok(items.Select(i => ToDto(i, groups)));
            })
            .RequireAuthorization(templates);

        app.MapPost("/api/checklist/templates", async (SaveChecklistTemplateItemRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var (kind, responsible) = await ValidTemplateAsync(request, db, ct);
                var position = request.Position ?? (await db.ChecklistTemplateItems.Where(i => i.Kind == kind).Select(i => (int?)i.Position).MaxAsync(ct) ?? -1) + 1;
                var row = new ChecklistTemplateItemRecord
                {
                    Kind = kind, Position = position, Title = request.Title!.Trim(), Description = Clean(request.Description), Responsible = responsible,
                    GroupId = request.GroupId, DueOffsetDays = request.DueOffsetDays!.Value,
                };
                db.ChecklistTemplateItems.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created(ToDto(row, await db.ChecklistGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct)));
            })
            .RequireAuthorization(templates);

        app.MapPut("/api/checklist/templates/{id:guid}", async (Guid id, SaveChecklistTemplateItemRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await db.ChecklistTemplateItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw ApiException.NotFound();
                var (kind, responsible) = await ValidTemplateAsync(request, db, ct);
                row.Kind = kind;
                row.Title = request.Title!.Trim();
                row.Description = Clean(request.Description);
                row.Responsible = responsible;
                row.GroupId = request.GroupId;
                row.DueOffsetDays = request.DueOffsetDays!.Value;
                row.Position = request.Position ?? row.Position;
                await db.SaveChangesAsync(ct);
                return Answer.Ok(ToDto(row, await db.ChecklistGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct)));
            })
            .RequireAuthorization(templates);

        // Lists that exist already keep their own copy of a point, so taking a point out of the template changes nothing there.
        app.MapDelete("/api/checklist/templates/{id:guid}", async (Guid id, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await db.ChecklistTemplateItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw ApiException.NotFound();
                db.ChecklistTemplateItems.Remove(row);
                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization(templates);

        app.MapGet("/api/checklist/settings", async (ChecklistService service, CancellationToken ct) =>
                Answer.Ok(new ChecklistSettingsDto((await service.GetSettingsAsync(ct)).AutoFrom?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))))
            .RequireAuthorization(templates);

        app.MapPut("/api/checklist/settings", async (SaveChecklistSettingsRequest request, PortalDbContext db, CancellationToken ct) =>
            {
                DateOnly? from = null;
                if (!string.IsNullOrWhiteSpace(request.AutoFrom))
                {
                    from = DateOnly.TryParseExact(request.AutoFrom, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed)
                        ? parsed
                        : throw ApiException.Validation("autoFrom", "Bitte ein Datum im Format JJJJ-MM-TT angeben.");
                }

                var row = await db.ChecklistSettings.FirstOrDefaultAsync(ct);
                if (row is null)
                {
                    row = new ChecklistSettingsRecord();
                    db.ChecklistSettings.Add(row);
                }

                row.AutoFrom = from;
                await db.SaveChangesAsync(ct);
                return Answer.Ok(new ChecklistSettingsDto(row.AutoFrom?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            })
            .RequireAuthorization(templates);

        // ------------------------------------------------------------------ lists
        app.MapGet("/api/checklist/overview", async (ClaimsPrincipal user, ReportAccess access, ChecklistService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var groups = await service.ActiveGroupsAsync(ct);
                var reach = access.ReachOf(user, PortalPrivileges.ChecklistReadAll);
                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                var people = (await db.People.AsNoTracking().ToListAsync(ct)).Where(p => InReach(reach, p)).ToDictionary(p => p.EmployeeId);
                var ids = people.Keys.ToList();
                var lists = await db.Checklists.AsNoTracking().Include(c => c.Items).Where(c => ids.Contains(c.EmployeeId)).ToListAsync(ct);
                return Answer.Ok(lists.OrderBy(l => people[l.EmployeeId].Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.Kind).Select(l =>
                {
                    var (done, total, overdue) = ChecklistRules.Progress(l.Items.Select(i => (i.State, i.DueOn)), today);
                    var teamOpen = l.Items.Count(i => i.State == ChecklistItemState.Open && service.Responsible(i, people[l.EmployeeId].HomeStoreId, groups).Contains(me));
                    return new ChecklistOverviewDto(l.Id, l.EmployeeId, people[l.EmployeeId].Name, l.Kind.ToString().ToLowerInvariant(), l.ReferenceDate, done, total, overdue, teamOpen);
                }));
            })
            .RequireAuthorization(readAll);

        app.MapGet("/api/checklist/{id:guid}", async (Guid id, ClaimsPrincipal user, ReportAccess access, ChecklistService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var activeGroups = await service.ActiveGroupsAsync(ct);
                var list = await db.Checklists.AsNoTracking().Include(c => c.Items).FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw ApiException.NotFound();
                var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == list.EmployeeId, ct);
                EnsureReach(access.ReachOf(user, PortalPrivileges.ChecklistReadAll), person, list.EmployeeId);
                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                var groups = await db.ChecklistGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, ct);
                var doneBy = list.Items.Select(i => i.DoneBy ?? Guid.Empty).Where(d => d != Guid.Empty).Distinct().ToList();
                var names = await db.People.AsNoTracking().Where(p => doneBy.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                return Answer.Ok(new ChecklistDetailDto(
                    list.Id, list.EmployeeId, person?.Name ?? string.Empty, list.Kind.ToString().ToLowerInvariant(), list.ReferenceDate,
                    [.. list.Items.OrderBy(i => i.Position).Select(i => new ChecklistItemDto(
                        i.Id, i.Position, i.Title, i.Description, i.Responsible.ToString().ToLowerInvariant(),
                        i.Responsible == ChecklistResponsible.StoreManager ? "Filialleitung" : groups.GetValueOrDefault(i.GroupId ?? Guid.Empty, string.Empty),
                        i.DueOn, i.State.ToString().ToLowerInvariant(), i.State == ChecklistItemState.Open && i.DueOn < today, i.DoneAt,
                        i.DoneBy is { } by ? names.GetValueOrDefault(by) : null, i.Note, service.Responsible(i, person?.HomeStoreId, activeGroups).Contains(me)))]));
            })
            .RequireAuthorization(readAll);

        // Name search for the pages of the lists: those who see lists search in their reach, those who maintain the templates (groups, members) among everybody.
        app.MapGet("/api/checklist/people", async (string? query, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var reach = access.ReachOf(user, PortalPrivileges.ChecklistReadAll);
                var maintains = access.ReachOf(user, PortalPrivileges.ChecklistManageTemplates) is not null;
                if (reach is null && !maintains)
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
                }

                var text = (query ?? string.Empty).Trim();
                if (text.Length < 2)
                {
                    return Answer.Ok(Array.Empty<ChecklistPersonDto>());
                }

                var pattern = "%" + EscapeLike(text) + "%";
                var found = await db.People.AsNoTracking().Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.PersonnelNumber, pattern, "\\")).OrderBy(p => p.Name).Take(200).ToListAsync(ct);
                return Answer.Ok(found.Where(p => maintains || InReach(reach, p)).Take(20).Select(p => new ChecklistPersonDto(p.EmployeeId, p.Name, p.PersonnelNumber, p.HomeStoreId, p.EntryDate, p.ExitDate)));
            })
            .RequireAuthorization();

        // Starts the list of a person by hand (the automatic start is off until the administration sets a start date).
        app.MapPost("/api/checklist/start", async (StartChecklistRequest request, ClaimsPrincipal user, ReportAccess access, ChecklistService service, PortalDbContext db, CancellationToken ct) =>
            {
                var kind = ParseKind(request.Kind);
                if (request.EmployeeId is null || kind == ChecklistKind.Unknown)
                {
                    throw ApiException.Validation(request.EmployeeId is null ? "employeeId" : "kind", request.EmployeeId is null ? Validator.Required : "Bitte Onboarding oder Offboarding wählen.");
                }

                var person = await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == request.EmployeeId, ct) ?? throw ApiException.NotFound();
                EnsureReach(access.ReachOf(user, PortalPrivileges.ChecklistReadAll), person, person.EmployeeId);
                var reference = kind == ChecklistKind.Onboarding ? person.EntryDate : person.ExitDate;
                if (reference is null)
                {
                    throw ApiException.Validation("employeeId", kind == ChecklistKind.Onboarding ? "Für diese Person ist kein Eintrittsdatum bekannt." : "Für diese Person ist kein Austrittsdatum hinterlegt.");
                }

                if (await db.Checklists.AnyAsync(c => c.EmployeeId == person.EmployeeId && c.Kind == kind, ct))
                {
                    throw ApiException.Conflict("Für diese Person gibt es diese Liste schon.");
                }

                var list = await service.StartAsync(person, kind, reference.Value, ct) ?? throw ApiException.Conflict("Die Vorlage hat noch keine Punkte.");
                await db.SaveChangesAsync(ct);
                return Answer.Created(new { id = list.Id });
            })
            .RequireAuthorization(readAll);

        // ------------------------------------------------------------------ my tasks, completing
        app.MapGet("/api/checklist/my-tasks", async (ClaimsPrincipal user, ChecklistService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = Me(user);
                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                var groups = await service.ActiveGroupsAsync(ct);
                var people = await db.People.AsNoTracking().ToDictionaryAsync(p => p.EmployeeId, ct);
                var lists = await db.Checklists.AsNoTracking().Include(c => c.Items).ToListAsync(ct);
                var tasks = new List<MyTaskDto>();
                foreach (var list in lists)
                {
                    people.TryGetValue(list.EmployeeId, out var person);
                    foreach (var item in list.Items.Where(i => i.State == ChecklistItemState.Open && service.Responsible(i, person?.HomeStoreId, groups).Contains(me)))
                    {
                        tasks.Add(new MyTaskDto(item.Id, list.Id, list.EmployeeId, person?.Name ?? string.Empty, list.Kind.ToString().ToLowerInvariant(), item.Title, item.Description, item.DueOn, item.DueOn < today));
                    }
                }

                return Answer.Ok(tasks.OrderBy(t => t.DueOn).ThenBy(t => t.PersonName, StringComparer.CurrentCultureIgnoreCase));
            })
            .RequireAuthorization();

        app.MapPost("/api/checklist/items/{id:guid}/complete", async (Guid id, CompleteChecklistItemRequest request, ClaimsPrincipal user, ReportAccess access, ChecklistService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var (item, list, person) = await FindItemAsync(id, db, ct);
                var me = Me(user);
                var groups = await service.ActiveGroupsAsync(ct);
                var responsible = service.Responsible(item, person?.HomeStoreId, groups).Contains(me);
                if (!responsible && !CanReadAll(access.ReachOf(user, PortalPrivileges.ChecklistReadAll), person, list.EmployeeId))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("complete"));
                }

                if (request.Note is { } note && note.Trim().Length > ChecklistRules.MaxNote)
                {
                    throw ApiException.Validation("note", $"Die Notiz ist zu lang (höchstens {ChecklistRules.MaxNote} Zeichen).");
                }

                if (item.State == ChecklistItemState.Open)
                {
                    item.State = ChecklistItemState.Done;
                    item.DoneAt = clock.GetUtcNow();
                    item.DoneBy = me == Guid.Empty ? null : me;
                    item.Note = Clean(request.Note);
                    await db.SaveChangesAsync(ct);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization();

        app.MapPost("/api/checklist/items/{id:guid}/reopen", async (Guid id, ClaimsPrincipal user, ReportAccess access, PortalDbContext db, CancellationToken ct) =>
            {
                var (item, list, person) = await FindItemAsync(id, db, ct);
                EnsureReach(access.ReachOf(user, PortalPrivileges.ChecklistReadAll), person, list.EmployeeId);
                if (item.State == ChecklistItemState.Done)
                {
                    item.State = ChecklistItemState.Open;
                    item.DoneAt = null;
                    item.DoneBy = null;
                    item.DueNotifiedAt = null;
                    await db.SaveChangesAsync(ct);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization(readAll);

        return app;
    }

    private static Guid Me(ClaimsPrincipal user) => Guid.TryParse(user.FindFirst(AppClaimTypes.EmployeeId)?.Value, out var id) ? id : Guid.Empty;

    private static string EscapeLike(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static ChecklistKind ParseKind(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        "onboarding" => ChecklistKind.Onboarding,
        "offboarding" => ChecklistKind.Offboarding,
        _ => ChecklistKind.Unknown,
    };

    private static ChecklistResponsible ParseResponsible(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "group" => ChecklistResponsible.Group,
        "storemanager" => ChecklistResponsible.StoreManager,
        _ => ChecklistResponsible.Unknown,
    };

    private static bool InReach(PrivilegeReach? reach, PersonRecord person) =>
        reach is not null && (reach.Unrestricted || reach.EmployeeIds.Contains(person.EmployeeId) || (person.HomeStoreId is { } store && reach.StoreIds.Contains(store)));

    private static bool CanReadAll(PrivilegeReach? reach, PersonRecord? person, Guid employeeId) =>
        reach is not null && (reach.Unrestricted || reach.EmployeeIds.Contains(employeeId) || (person?.HomeStoreId is { } store && reach.StoreIds.Contains(store)));

    private static void EnsureReach(PrivilegeReach? reach, PersonRecord? person, Guid employeeId)
    {
        if (!CanReadAll(reach, person, employeeId))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("read"));
        }
    }

    private static async Task<(ChecklistItemRecord Item, ChecklistRecord List, PersonRecord? Person)> FindItemAsync(Guid id, PortalDbContext db, CancellationToken ct)
    {
        var item = await db.ChecklistItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw ApiException.NotFound();
        var list = await db.Checklists.AsNoTracking().FirstAsync(c => c.Id == item.ChecklistId, ct);
        return (item, list, await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.EmployeeId == list.EmployeeId, ct));
    }

    private static async Task<List<ChecklistGroupDto>> GroupsAsync(PortalDbContext db, CancellationToken ct)
    {
        var groups = await db.ChecklistGroups.AsNoTracking().Include(g => g.Members).OrderBy(g => g.Name).ToListAsync(ct);
        var roleRows = (await db.PersonRoles.AsNoTracking().ToListAsync(ct)).Where(r => r.Roles.Length > 0).ToList();
        List<Guid> RoleHolders(ChecklistGroupRecord g) => g.RoleName is { } role ? [.. roleRows.Where(r => r.Roles.Contains(role, StringComparer.Ordinal)).Select(r => r.EmployeeId)] : [];
        var ids = groups.SelectMany(g => g.Members.Select(m => m.EmployeeId).Concat(RoleHolders(g))).Distinct().ToList();
        var names = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
        List<ChecklistGroupMemberDto> Dtos(IEnumerable<Guid> people) =>
            [.. people.Select(id => new ChecklistGroupMemberDto(id, names.GetValueOrDefault(id, string.Empty))).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)];
        return [.. groups.Select(g => new ChecklistGroupDto(g.Id, g.Name, g.IsActive, g.RoleName, Dtos(g.Members.Select(m => m.EmployeeId)), Dtos(RoleHolders(g))))];
    }

    private static async Task<string> ValidGroupAsync(SaveChecklistGroupRequest request, Guid? except, PortalDbContext db, CancellationToken ct)
    {
        var validator = new Validator();
        validator.RequiredText("name", string.IsNullOrWhiteSpace(request.Name) ? request.RoleName : request.Name, 100);
        if (request.MemberIds is null)
        {
            validator.Add("memberIds", Validator.Required);
        }

        validator.ThrowIfInvalid();
        var name = (string.IsNullOrWhiteSpace(request.Name) ? request.RoleName : request.Name)!.Trim();
        if (Clean(request.RoleName) is { } role && !(await db.PersonRoles.AsNoTracking().ToListAsync(ct)).Any(r => r.Roles.Contains(role, StringComparer.Ordinal)))
        {
            throw ApiException.Validation("roleName", "Diese Rolle gibt es nicht oder niemand hat sie.");
        }

        var known = request.MemberIds!.Distinct().ToList();
        if (await db.People.CountAsync(p => known.Contains(p.EmployeeId), ct) != known.Count)
        {
            throw ApiException.Validation("memberIds", "Mindestens eine Person ist unbekannt.");
        }

        if (await db.ChecklistGroups.AnyAsync(g => EF.Functions.ILike(g.Name, EscapeLike(name), "\\") && g.Id != except, ct))
        {
            throw ApiException.Conflict("Eine Gruppe mit diesem Namen gibt es schon.");
        }

        return name;
    }

    private static async Task<(ChecklistKind Kind, ChecklistResponsible Responsible)> ValidTemplateAsync(SaveChecklistTemplateItemRequest request, PortalDbContext db, CancellationToken ct)
    {
        var kind = ParseKind(request.Kind);
        var responsible = ParseResponsible(request.Responsible);
        var problems = ChecklistRules.ValidateTemplateItem(kind, request.Title, request.Description, responsible, request.GroupId, request.DueOffsetDays ?? int.MaxValue).ToList();
        if (request.DueOffsetDays is null)
        {
            problems.RemoveAll(p => p.Field == "dueOffsetDays");
            problems.Add(new("dueOffsetDays", Validator.Required));
        }

        if (problems.Count > 0)
        {
            throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
        }

        if (request.GroupId is { } groupId && !await db.ChecklistGroups.AnyAsync(g => g.Id == groupId && g.IsActive, ct))
        {
            throw ApiException.Validation("groupId", "Diese Gruppe gibt es nicht oder sie ist nicht aktiv.");
        }

        return (kind, responsible);
    }

    private static ChecklistTemplateItemDto ToDto(ChecklistTemplateItemRecord i, IReadOnlyDictionary<Guid, string> groups) =>
        new(i.Id, i.Kind.ToString().ToLowerInvariant(), i.Position, i.Title, i.Description, i.Responsible.ToString().ToLowerInvariant(), i.GroupId, i.GroupId is { } g ? groups.GetValueOrDefault(g) : null, i.DueOffsetDays);
}
