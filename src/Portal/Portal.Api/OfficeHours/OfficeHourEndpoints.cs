using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Portal.Api.Http;
using Portal.Core;
using Portal.Core.OfficeHours;
using Portal.Infrastructure;
using Portal.Infrastructure.OfficeHours;
using Shared.Authorization;

namespace Portal.Api.OfficeHours;

public sealed record OfficeHourPersonDto(Guid Id, string Name);

public sealed record OfficeHourTopicDto(Guid Id, string Name, bool IsActive, IReadOnlyList<OfficeHourPersonDto> Persons);

public sealed record OfficeHourDepartmentDto(Guid Id, string Name, string RoleName, bool IsActive, int TeamSize, IReadOnlyList<OfficeHourTopicDto> Topics);

public sealed record OfficeHourRoleDto(string Name, int Members);

public sealed record OfficeHourSearchPersonDto(Guid EmployeeId, string Name, string PersonnelNumber);

public sealed record SaveOfficeHourDepartmentRequest(string? Name, string? RoleName, bool? IsActive);

public sealed record SaveOfficeHourTopicRequest(string? Name, bool? IsActive, List<Guid>? PersonIds);

/// <summary>The departments as everybody sees them when asking: name and the active topics. The appointments are by <b>phone</b>.</summary>
public sealed record OfficeHourOfferDto(Guid Id, string Name, IReadOnlyList<OfficeHourOfferTopicDto> Topics);

public sealed record OfficeHourOfferTopicDto(Guid Id, string Name);

public sealed record OfficeHourSlotDto(Guid RuleId, DateTimeOffset Start, DateTimeOffset End, bool RequestedByMe);

public sealed record CreateOfficeHourRequest(Guid? DepartmentId, Guid? TopicId, Guid? RuleId, DateTimeOffset? Start, string? Note, string? CallbackNumber);

public sealed record DecideOfficeHourRequest(string? Reason);

public sealed record OfficeHourRequestDto(
    Guid Id, Guid DepartmentId, string DepartmentName, Guid TopicId, string TopicName, DateTimeOffset Start, DateTimeOffset End, string Status,
    string? ConfirmedByName, string? DecisionReason, string Note, string CallbackNumber, bool CanCancel, string OutlookLink);

/// <summary>A confirmed appointment on the start page: <c>Role</c> is <c>requester</c> (asked for it) or <c>confirmer</c> (confirmed it); <c>OtherName</c> is the other person.</summary>
public sealed record OfficeHourUpcomingDto(
    Guid Id, DateTimeOffset Start, DateTimeOffset End, string DepartmentName, string TopicName, string Role, string OtherName, string CallbackNumber, string OutlookLink);

/// <summary>One day of one rule in the month view of the team: <c>Cancelled</c> when the day was taken out, with the open (<c>Requested</c>) and confirmed requests for it.</summary>
public sealed record OfficeHourOccurrenceDto(Guid RuleId, Guid TopicId, string TopicName, DateOnly Date, TimeOnly StartTime, TimeOnly EndTime, bool Cancelled, int Requested, int Confirmed);

public sealed record OfficeHourTeamRequestDto(
    Guid Id, Guid TopicId, string TopicName, DateTimeOffset Start, DateTimeOffset End, string Status, Guid RequesterId, string RequesterName, string Note, string CallbackNumber,
    Guid? ConfirmedBy, string? ConfirmedByName, string? DecisionReason, bool CanAnswer);

public sealed record OfficeHourAwayDto(Guid Id, Guid EmployeeId, string Name, DateOnly From, DateOnly To, Guid? TopicId, string? TopicName);

public sealed record OfficeHourCalendarDto(IReadOnlyList<OfficeHourTeamRequestDto> Requests, IReadOnlyList<OfficeHourAwayDto> Away);

public sealed record SaveOfficeHourRuleRequest(
    Guid? TopicId, DateOnly? StartDate, string? StartTime, string? EndTime, int? SlotMinutes, string? Frequency, int? Interval, List<int>? Weekdays,
    string? Mode, int? Day, int? Nth, int? Weekday, DateOnly? Until, int? Count);

public sealed record OfficeHourRuleDto(
    Guid Id, Guid TopicId, string TopicName, string CreatedByName, DateOnly StartDate, string StartTime, string EndTime, int SlotMinutes, string Frequency, int Interval,
    IReadOnlyList<int> Weekdays, string Mode, int Day, int Nth, int Weekday, DateOnly? Until, int? Count, bool IsActive, IReadOnlyList<DateOnly> CancelledDates);

public sealed record CancelOfficeHourDateRequest(DateOnly? Date);

public sealed record SaveOfficeHourAwayRequest(DateOnly? From, DateOnly? To, Guid? TopicId);

public sealed record OfficeHourTeamDto(Guid Id, string Name, IReadOnlyList<OfficeHourTeamTopicDto> Topics, IReadOnlyList<OfficeHourPersonDto> Members);

public sealed record OfficeHourTeamTopicDto(Guid Id, string Name, bool IsActive, bool IAnswer);

/// <summary>
/// Office hours (decision 54). Everybody may <b>ask</b> for an appointment (a request, no promise) at a department of the Head Office; the team of the department
/// (the people with its role) answers: whoever confirms is responsible. Note and callback number are class 2 and only visible to the team and the person who asked.
/// The administration (<c>officehours:manage</c>) creates the departments, links them to a role and sets the topics and who answers them.
/// </summary>
public static partial class OfficeHourEndpoints
{
    [GeneratedRegex(@"^[0-9+()/ \-]{5,40}$")]
    private static partial Regex PhoneRegex();

    public static WebApplication MapOfficeHourEndpoints(this WebApplication app)
    {
        var manage = AppPolicies.Privilege(PortalPrivileges.OfficeHoursManage);
        var ask = AppPolicies.Privilege(PortalPrivileges.OfficeHoursRequestOwn);

        MapAdministration(app, manage);
        MapAsking(app, ask);
        MapTeam(app);
        return app;
    }

    // ------------------------------------------------------------------ administration
    private static void MapAdministration(WebApplication app, string manage)
    {
        app.MapGet("/api/office-hours/admin/roles", async (PortalDbContext db, CancellationToken ct) =>
                Answer.Ok((await db.PersonRoles.AsNoTracking().ToListAsync(ct)).SelectMany(r => r.Roles).Where(r => !EveryoneRoles.Contains(r)).GroupBy(r => r, StringComparer.Ordinal)
                    .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => new OfficeHourRoleDto(g.Key, g.Count()))))
            .RequireAuthorization(manage);

        // Name search for the topics (who answers them), from the copy of the employees.
        app.MapGet("/api/office-hours/admin/people", async (string? query, PortalDbContext db, CancellationToken ct) =>
            {
                var text = (query ?? string.Empty).Trim();
                if (text.Length < 2)
                {
                    return Answer.Ok(Array.Empty<OfficeHourSearchPersonDto>());
                }

                var pattern = "%" + EscapeLike(text) + "%";
                var found = await db.People.AsNoTracking().Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.PersonnelNumber, pattern, "\\")).OrderBy(p => p.Name).Take(20).ToListAsync(ct);
                return Answer.Ok(found.Select(p => new OfficeHourSearchPersonDto(p.EmployeeId, p.Name, p.PersonnelNumber)));
            })
            .RequireAuthorization(manage);

        app.MapGet("/api/office-hours/admin/departments", async (OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
                Answer.Ok(await DepartmentsAsync(service, db, ct)))
            .RequireAuthorization(manage);

        app.MapPost("/api/office-hours/admin/departments", async (SaveOfficeHourDepartmentRequest request, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                var (name, role) = await ValidDepartmentAsync(request, null, db, ct);
                var row = new OfficeHourDepartmentRecord { Name = name, RoleName = role, IsActive = request.IsActive ?? true };
                db.OfficeHourDepartments.Add(row);
                db.OfficeHourTopics.Add(new OfficeHourTopicRecord { DepartmentId = row.Id, Name = "Allgemein" }); // every department has at least one topic to ask about
                await db.SaveChangesAsync(ct);
                return Answer.Created((await DepartmentsAsync(service, db, ct)).Single(d => d.Id == row.Id));
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/office-hours/admin/departments/{id:guid}", async (Guid id, SaveOfficeHourDepartmentRequest request, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                var row = await db.OfficeHourDepartments.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw ApiException.NotFound();
                var (name, role) = await ValidDepartmentAsync(request, id, db, ct);
                row.Name = name;
                row.RoleName = role;
                row.IsActive = request.IsActive ?? row.IsActive;
                await db.SaveChangesAsync(ct);
                return Answer.Ok((await DepartmentsAsync(service, db, ct)).Single(d => d.Id == id));
            })
            .RequireAuthorization(manage);

        app.MapPost("/api/office-hours/admin/departments/{id:guid}/topics", async (Guid id, SaveOfficeHourTopicRequest request, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                if (!await db.OfficeHourDepartments.AnyAsync(d => d.Id == id, ct))
                {
                    throw ApiException.NotFound();
                }

                var name = await ValidTopicAsync(request, id, null, db, ct);
                var topic = new OfficeHourTopicRecord { DepartmentId = id, Name = name, IsActive = request.IsActive ?? true };
                topic.Persons = [.. request.PersonIds!.Distinct().Select(p => new OfficeHourTopicPersonRecord { TopicId = topic.Id, EmployeeId = p })];
                db.OfficeHourTopics.Add(topic);
                await db.SaveChangesAsync(ct);
                return Answer.Created((await DepartmentsAsync(service, db, ct)).Single(d => d.Id == id));
            })
            .RequireAuthorization(manage);

        app.MapPut("/api/office-hours/admin/topics/{id:guid}", async (Guid id, SaveOfficeHourTopicRequest request, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                var topic = await db.OfficeHourTopics.Include(t => t.Persons).FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw ApiException.NotFound();
                topic.Name = await ValidTopicAsync(request, topic.DepartmentId, id, db, ct);
                topic.IsActive = request.IsActive ?? topic.IsActive;
                var wanted = request.PersonIds!.Distinct().ToHashSet();
                db.OfficeHourTopicPersons.RemoveRange(topic.Persons.Where(p => !wanted.Contains(p.EmployeeId)));
                foreach (var person in wanted.Where(w => topic.Persons.All(p => p.EmployeeId != w)))
                {
                    db.OfficeHourTopicPersons.Add(new OfficeHourTopicPersonRecord { TopicId = id, EmployeeId = person });
                }

                await db.SaveChangesAsync(ct);
                return Answer.Ok((await DepartmentsAsync(service, db, ct)).Single(d => d.Id == topic.DepartmentId));
            })
            .RequireAuthorization(manage);
    }

    // ------------------------------------------------------------------ asking
    private static void MapAsking(WebApplication app, string ask)
    {
        app.MapGet("/api/office-hours/departments", async (PortalDbContext db, CancellationToken ct) =>
            {
                var topics = await db.OfficeHourTopics.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(ct);
                var departments = await db.OfficeHourDepartments.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.Name).ToListAsync(ct);
                return Answer.Ok(departments.Select(d => new OfficeHourOfferDto(d.Id, d.Name, [.. topics.Where(t => t.DepartmentId == d.Id).Select(t => new OfficeHourOfferTopicDto(t.Id, t.Name))])));
            })
            .RequireAuthorization(ask);

        // The free slots of a topic (default: the next 14 days).
        app.MapGet("/api/office-hours/slots", async (Guid departmentId, Guid topicId, DateOnly? from, DateOnly? to, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var (department, topic) = await FindOfferAsync(departmentId, topicId, db, ct);
                var now = clock.GetUtcNow();
                var first = from ?? service.LocalDate(now);
                var last = to ?? first.AddDays(14);
                if (last < first || last > first.AddDays(OfficeHourSlots.MaxDaysAhead + 1))
                {
                    throw ApiException.Validation("to", $"Es lassen sich höchstens {OfficeHourSlots.MaxDaysAhead} Tage im Voraus anzeigen.");
                }

                var me = user.EmployeeIdOrEmpty();
                var mine = (await db.OfficeHourRequests.AsNoTracking().Where(r => r.RequesterId == me && r.TopicId == topicId && (r.Status == OfficeHourRequestStatus.Requested || r.Status == OfficeHourRequestStatus.Confirmed)).Select(r => new { r.RuleId, r.SlotStart }).ToListAsync(ct))
                    .Select(r => (r.RuleId, r.SlotStart)).ToHashSet();
                return Answer.Ok((await service.SlotsAsync(department, topic, first, last, now, ct)).Select(s => new OfficeHourSlotDto(s.RuleId, s.Start, s.End, mine.Contains((s.RuleId, s.Start)))));
            })
            .RequireAuthorization(ask);

        app.MapPost("/api/office-hours/requests", async (CreateOfficeHourRequest request, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var validator = new Validator();
                validator.RequiredText("note", request.Note, 1000);
                validator.RequiredText("callbackNumber", request.CallbackNumber, 40);
                if (!string.IsNullOrWhiteSpace(request.CallbackNumber) && !PhoneRegex().IsMatch(request.CallbackNumber.Trim()))
                {
                    validator.Add("callbackNumber", "Bitte eine Rückrufnummer angeben (Ziffern, Leerzeichen, + und Bindestriche).");
                }

                if (request.Start is null)
                {
                    validator.Add("start", Validator.Required);
                }

                if (request.RuleId is null)
                {
                    validator.Add("ruleId", Validator.Required);
                }

                validator.ThrowIfInvalid();
                var (department, topic) = await FindOfferAsync(request.DepartmentId ?? Guid.Empty, request.TopicId ?? Guid.Empty, db, ct);
                var now = clock.GetUtcNow();
                var start = request.Start!.Value.ToUniversalTime();
                var date = service.LocalDate(start);
                var slot = (await service.SlotsAsync(department, topic, date, date, now, ct)).FirstOrDefault(s => s.RuleId == request.RuleId && s.Start == start);
                if (slot == default)
                {
                    throw ApiException.Conflict("Dieser Termin ist nicht (mehr) frei. Bitte einen anderen wählen.");
                }

                var me = user.EmployeeIdOrEmpty();
                var overlapping = await db.OfficeHourRequests.AnyAsync(r => r.RequesterId == me && (r.Status == OfficeHourRequestStatus.Requested || r.Status == OfficeHourRequestStatus.Confirmed) && r.SlotStart < slot.End && r.SlotEnd > slot.Start, ct);
                if (overlapping)
                {
                    throw ApiException.Conflict("Zu dieser Zeit haben Sie schon einen Termin oder eine Anfrage.");
                }

                var row = new OfficeHourRequestRecord
                {
                    RuleId = slot.RuleId, DepartmentId = department.Id, TopicId = topic.Id, SlotStart = slot.Start, SlotEnd = slot.End, RequesterId = me, Note = request.Note!.Trim(),
                    CallbackNumber = request.CallbackNumber!.Trim(), Status = OfficeHourRequestStatus.Requested, CreatedAt = now,
                };
                db.OfficeHourRequests.Add(row);
                notifier.Send(OfficeHourNotifier.Requested, $"{row.Id}", await service.PresentAsync(department, topic, date, ct), row.Id, "/office-hours/team", except: me);
                await db.SaveChangesAsync(ct);
                return Answer.Created(await ToRequestDtoAsync(row, db, now, ct));
            })
            .RequireAuthorization(ask);

        app.MapGet("/api/office-hours/my-requests", async (ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var rows = await db.OfficeHourRequests.AsNoTracking().Where(r => r.RequesterId == me).OrderByDescending(r => r.SlotStart).Take(200).ToListAsync(ct);
                var now = clock.GetUtcNow();
                var result = new List<OfficeHourRequestDto>();
                foreach (var row in rows)
                {
                    result.Add(await ToRequestDtoAsync(row, db, now, ct));
                }

                return Answer.Ok(result);
            })
            .RequireAuthorization(ask);

        // The next confirmed appointments of the person: the ones asked for and the ones confirmed (for the start page). No right needed: it only lists the person's own.
        app.MapGet("/api/office-hours/upcoming", async (ClaimsPrincipal user, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var now = clock.GetUtcNow();
                var rows = await db.OfficeHourRequests.AsNoTracking()
                    .Where(r => r.Status == OfficeHourRequestStatus.Confirmed && r.SlotEnd >= now && (r.RequesterId == me || r.ConfirmedBy == me))
                    .OrderBy(r => r.SlotStart).Take(10).ToListAsync(ct);
                var departments = await db.OfficeHourDepartments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
                var topics = await db.OfficeHourTopics.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
                var ids = rows.Select(r => r.RequesterId).Concat(rows.Select(r => r.ConfirmedBy ?? Guid.Empty)).Distinct().ToList();
                var names = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                return Answer.Ok(rows.Select(r =>
                {
                    var confirmer = r.ConfirmedBy == me;
                    var department = departments.GetValueOrDefault(r.DepartmentId, string.Empty);
                    var topic = topics.GetValueOrDefault(r.TopicId, string.Empty);
                    return new OfficeHourUpcomingDto(
                        r.Id, r.SlotStart, r.SlotEnd, department, topic, confirmer ? "confirmer" : "requester",
                        confirmer ? names.GetValueOrDefault(r.RequesterId, string.Empty) : names.GetValueOrDefault(r.ConfirmedBy ?? Guid.Empty, string.Empty),
                        r.CallbackNumber, OfficeHourCalendar.OutlookLink($"Sprechstunde {department}: {topic}", "Telefonischer Termin.", r.SlotStart, r.SlotEnd));
                }).ToList());
            })
            .RequireAuthorization();

        // The calendar file of an appointment (the person who asked, or the team).
        app.MapGet("/api/office-hours/requests/{id:guid}/ics", async (Guid id, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, TimeProvider clock, PortalCalendar calendar, HttpContext http, CancellationToken ct) =>
            {
                var row = await db.OfficeHourRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw ApiException.NotFound();
                var department = await db.OfficeHourDepartments.AsNoTracking().FirstAsync(d => d.Id == row.DepartmentId, ct);
                var me = user.EmployeeIdOrEmpty();
                if (row.RequesterId != me && !(await service.TeamAsync(department, ct)).Contains(me))
                {
                    throw ApiException.NotFound();
                }

                var topic = await db.OfficeHourTopics.AsNoTracking().FirstAsync(t => t.Id == row.TopicId, ct);
                var summary = $"Sprechstunde {department.Name}: {topic.Name}" + (row.Status == OfficeHourRequestStatus.Confirmed ? string.Empty : " (angefragt, noch nicht bestätigt)");
                var file = OfficeHourCalendar.Ics(row.Id, summary, "Telefonischer Termin. Das Team ruft zum Termin an.", row.SlotStart, row.SlotEnd, clock.GetUtcNow());
                http.Response.HardenPrivate();
                return Results.File(System.Text.Encoding.UTF8.GetBytes(file), "text/calendar; charset=utf-8", "sprechstunde.ics");
            })
            .RequireAuthorization();

        // Cancelling: the person who asked until 24 hours before, the team (the ones who answer the topic) at any time.
        app.MapPost("/api/office-hours/requests/{id:guid}/cancel", async (Guid id, DecideOfficeHourRequest request, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var row = await db.OfficeHourRequests.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw ApiException.NotFound();
                var department = await db.OfficeHourDepartments.AsNoTracking().FirstAsync(d => d.Id == row.DepartmentId, ct);
                var topic = await db.OfficeHourTopics.AsNoTracking().FirstAsync(t => t.Id == row.TopicId, ct);
                var me = user.EmployeeIdOrEmpty();
                var now = clock.GetUtcNow();
                var byRequester = row.RequesterId == me;
                var byTeam = !byRequester && (await service.ResponsibleAsync(department, topic, ct)).Contains(me);
                if (!byRequester && !byTeam)
                {
                    throw ApiException.NotFound();
                }

                if (row.Status is not (OfficeHourRequestStatus.Requested or OfficeHourRequestStatus.Confirmed))
                {
                    throw ApiException.Conflict("Diese Anfrage ist nicht mehr offen.");
                }

                if (byRequester && !OfficeHourSlots.CanCancel(row.SlotStart, now))
                {
                    throw ApiException.Conflict("Eine Stornierung ist nur bis 24 Stunden vor dem Termin möglich.");
                }

                if (request.Reason is { } reason && reason.Trim().Length > 500)
                {
                    throw ApiException.Validation("reason", "Die Begründung ist zu lang (höchstens 500 Zeichen).");
                }

                var wasConfirmed = row.Status == OfficeHourRequestStatus.Confirmed;
                row.Status = OfficeHourRequestStatus.Cancelled;
                row.DecidedAt = now;
                row.DecisionReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
                if (byRequester)
                {
                    var team = wasConfirmed && row.ConfirmedBy is { } confirmer ? [confirmer] : await service.PresentAsync(department, topic, service.LocalDate(row.SlotStart), ct);
                    notifier.Send(OfficeHourNotifier.CancelledByRequester, $"{row.Id}", team, row.Id, "/office-hours/team", except: me);
                }
                else
                {
                    notifier.Send(OfficeHourNotifier.CancelledByTeam, $"{row.Id}", [row.RequesterId], row.Id, "/office-hours");
                }

                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization();
    }

    // ------------------------------------------------------------------ team
    private static void MapTeam(WebApplication app)
    {
        // The departments the person belongs to (by role) with their topics, the team and which topics the person answers.
        app.MapGet("/api/office-hours/team", async (ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var result = new List<OfficeHourTeamDto>();
                var topics = await db.OfficeHourTopics.AsNoTracking().Include(t => t.Persons).OrderBy(t => t.Name).ToListAsync(ct);
                foreach (var department in await db.OfficeHourDepartments.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.Name).ToListAsync(ct))
                {
                    var team = await service.TeamAsync(department, ct);
                    if (!team.Contains(me))
                    {
                        continue;
                    }

                    var names = await db.People.AsNoTracking().Where(p => team.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                    var own = topics.Where(t => t.DepartmentId == department.Id).Select(t => new OfficeHourTeamTopicDto(t.Id, t.Name, t.IsActive, t.Persons.Count == 0 || t.Persons.Any(p => p.EmployeeId == me))).ToList();
                    result.Add(new OfficeHourTeamDto(department.Id, department.Name, own, [.. team.Select(id => new OfficeHourPersonDto(id, names.GetValueOrDefault(id, string.Empty))).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)]));
                }

                return Answer.Ok(result);
            })
            .RequireAuthorization();

        // ---- rules
        app.MapGet("/api/office-hours/team/{departmentId:guid}/rules", async (Guid departmentId, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                var rules = await db.OfficeHourRules.AsNoTracking().Where(r => r.DepartmentId == departmentId && r.IsActive).OrderBy(r => r.StartDate).ToListAsync(ct);
                var ids = rules.Select(r => r.Id).ToList();
                var cancelled = (await db.OfficeHourCancelled.AsNoTracking().Where(c => ids.Contains(c.RuleId)).ToListAsync(ct)).ToLookup(c => c.RuleId, c => c.Date);
                var topics = await db.OfficeHourTopics.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
                var people = await db.People.AsNoTracking().Where(p => rules.Select(r => r.CreatedBy).Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                return Answer.Ok(rules.Select(r => ToRuleDto(r, topics.GetValueOrDefault(r.TopicId, string.Empty), people.GetValueOrDefault(r.CreatedBy, string.Empty), [.. cancelled[r.Id].Order()])));
            })
            .RequireAuthorization();

        app.MapPost("/api/office-hours/team/{departmentId:guid}/rules", async (Guid departmentId, SaveOfficeHourRuleRequest request, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                var row = new OfficeHourRuleRecord { DepartmentId = departmentId, CreatedBy = user.EmployeeIdOrEmpty(), CreatedAt = clock.GetUtcNow() };
                await ApplyRuleAsync(row, request, db, ct);
                db.OfficeHourRules.Add(row);
                await db.SaveChangesAsync(ct);
                return Answer.Created(new { id = row.Id });
            })
            .RequireAuthorization();

        app.MapPut("/api/office-hours/team/{departmentId:guid}/rules/{id:guid}", async (Guid departmentId, Guid id, SaveOfficeHourRuleRequest request, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                var row = await db.OfficeHourRules.FirstOrDefaultAsync(r => r.Id == id && r.DepartmentId == departmentId && r.IsActive, ct) ?? throw ApiException.NotFound();
                await ApplyRuleAsync(row, request, db, ct);
                await db.SaveChangesAsync(ct);
                await ReevaluateAsync(service, notifier, db, clock, id, ct);
                return Answer.NoContent();
            })
            .RequireAuthorization();

        // Taking a rule away does not touch the past; open requests for it are cancelled and the people told.
        app.MapDelete("/api/office-hours/team/{departmentId:guid}/rules/{id:guid}", async (Guid departmentId, Guid id, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                var row = await db.OfficeHourRules.FirstOrDefaultAsync(r => r.Id == id && r.DepartmentId == departmentId && r.IsActive, ct) ?? throw ApiException.NotFound();
                row.IsActive = false;
                await db.SaveChangesAsync(ct);
                await ReevaluateAsync(service, notifier, db, clock, id, ct);
                return Answer.NoContent();
            })
            .RequireAuthorization();

        // A single date of a rule does not take place (the rule stays).
        app.MapPost("/api/office-hours/team/{departmentId:guid}/rules/{id:guid}/cancel-date", async (Guid departmentId, Guid id, CancelOfficeHourDateRequest request, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                if (request.Date is not { } date)
                {
                    throw ApiException.Validation("date", Validator.Required);
                }

                var rule = await db.OfficeHourRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.DepartmentId == departmentId && r.IsActive, ct) ?? throw ApiException.NotFound();
                if (!OfficeHourDates.Dates(rule.StartDate, rule.ToRecurrence(), date, date).Any())
                {
                    throw ApiException.Validation("date", "An diesem Tag findet die Sprechstunde nicht statt.");
                }

                if (!await db.OfficeHourCancelled.AnyAsync(c => c.RuleId == id && c.Date == date, ct))
                {
                    db.OfficeHourCancelled.Add(new OfficeHourCancelledRecord { RuleId = id, Date = date });
                    await db.SaveChangesAsync(ct);
                    await ReevaluateAsync(service, notifier, db, clock, id, ct);
                }

                return Answer.NoContent();
            })
            .RequireAuthorization();

        app.MapDelete("/api/office-hours/team/{departmentId:guid}/rules/{id:guid}/cancel-date/{date}", async (Guid departmentId, Guid id, DateOnly date, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                await db.OfficeHourCancelled.Where(c => c.RuleId == id && c.Date == date).ExecuteDeleteAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization();

        // The days the office hours of the department take place in a period (for the month view where the team maintains them): every day of every rule, cancelled ones marked.
        app.MapGet("/api/office-hours/team/{departmentId:guid}/occurrences", async (Guid departmentId, DateOnly from, DateOnly to, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, PortalCalendar calendar, CancellationToken ct) =>
            {
                await EnsureTeamAsync(departmentId, user, service, db, ct);
                if (to < from || to > from.AddDays(100))
                {
                    throw ApiException.Validation("to", "Der Zeitraum darf höchstens 100 Tage umfassen.");
                }

                var rules = await db.OfficeHourRules.AsNoTracking().Where(r => r.DepartmentId == departmentId && r.IsActive).ToListAsync(ct);
                var ids = rules.Select(r => r.Id).ToList();
                var cancelled = (await db.OfficeHourCancelled.AsNoTracking().Where(c => ids.Contains(c.RuleId)).ToListAsync(ct)).Select(c => (c.RuleId, c.Date)).ToHashSet();
                var topics = await db.OfficeHourTopics.AsNoTracking().Where(t => t.DepartmentId == departmentId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
                var open = (await db.OfficeHourRequests.AsNoTracking().Where(r => ids.Contains(r.RuleId) && (r.Status == OfficeHourRequestStatus.Requested || r.Status == OfficeHourRequestStatus.Confirmed)).ToListAsync(ct))
                    .GroupBy(r => (r.RuleId, Date: service.LocalDate(r.SlotStart))).ToDictionary(g => g.Key, g => g.ToList());
                var result = new List<OfficeHourOccurrenceDto>();
                foreach (var rule in rules)
                {
                    foreach (var date in OfficeHourDates.Dates(rule.StartDate, rule.ToRecurrence(), from, to))
                    {
                        var requests = open.GetValueOrDefault((rule.Id, date)) ?? [];
                        result.Add(new OfficeHourOccurrenceDto(
                            rule.Id, rule.TopicId, topics.GetValueOrDefault(rule.TopicId, string.Empty), date, rule.StartTime, rule.EndTime, cancelled.Contains((rule.Id, date)),
                            requests.Count(r => r.Status == OfficeHourRequestStatus.Requested), requests.Count(r => r.Status == OfficeHourRequestStatus.Confirmed)));
                    }
                }

                return Answer.Ok(result.OrderBy(o => o.Date).ThenBy(o => o.StartTime).ToList());
            })
            .RequireAuthorization();

        // ---- calendar and requests of the team
        app.MapGet("/api/office-hours/team/{departmentId:guid}/calendar", async (Guid departmentId, DateOnly? from, DateOnly? to, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var department = await EnsureTeamAsync(departmentId, user, service, db, ct);
                var first = from ?? service.LocalDate(clock.GetUtcNow());
                var last = to ?? first.AddDays(30);
                var team = await service.TeamAsync(department, ct);
                var rows = await TeamRequestsAsync(department, user, service, db, r => r.Status != OfficeHourRequestStatus.Declined && r.Status != OfficeHourRequestStatus.Cancelled, first, last, ct);
                var away = (await db.OfficeHourAway.AsNoTracking().Where(a => team.Contains(a.EmployeeId) && a.To >= first && a.From <= last).OrderBy(a => a.From).ToListAsync(ct));
                var names = await db.People.AsNoTracking().Where(p => team.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
                var topics = await db.OfficeHourTopics.AsNoTracking().Where(t => t.DepartmentId == departmentId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
                return Answer.Ok(new OfficeHourCalendarDto(rows, [.. away.Select(a => new OfficeHourAwayDto(a.Id, a.EmployeeId, names.GetValueOrDefault(a.EmployeeId, string.Empty), a.From, a.To, a.TopicId, a.TopicId is { } t ? topics.GetValueOrDefault(t) : null))]));
            })
            .RequireAuthorization();

        app.MapGet("/api/office-hours/team/{departmentId:guid}/requests", async (Guid departmentId, string? status, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, CancellationToken ct) =>
            {
                var department = await EnsureTeamAsync(departmentId, user, service, db, ct);
                var all = string.Equals(status, "all", StringComparison.OrdinalIgnoreCase);
                return Answer.Ok(await TeamRequestsAsync(department, user, service, db, r => all || r.Status == OfficeHourRequestStatus.Requested, null, null, ct));
            })
            .RequireAuthorization();

        app.MapPost("/api/office-hours/team/requests/{id:guid}/confirm", async (Guid id, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var (row, department, topic) = await FindForAnswerAsync(id, user, service, db, clock, ct);
                var now = clock.GetUtcNow();
                if (await db.OfficeHourRequests.AnyAsync(r => r.RuleId == row.RuleId && r.SlotStart == row.SlotStart && r.Status == OfficeHourRequestStatus.Confirmed, ct))
                {
                    throw ApiException.Conflict("Dieser Termin ist schon vergeben.");
                }

                var me = user.EmployeeIdOrEmpty();
                if (!(await service.PresentAsync(department, topic, service.LocalDate(row.SlotStart), ct)).Contains(me))
                {
                    throw ApiException.Conflict("Sie sind zu diesem Termin außer Haus.");
                }

                row.Status = OfficeHourRequestStatus.Confirmed;
                row.ConfirmedBy = me;
                row.DecidedAt = now;
                notifier.Send(OfficeHourNotifier.Confirmed, $"{row.Id}", [row.RequesterId], row.Id, "/office-hours");
                // the others who asked for the same slot are told that it is taken
                foreach (var other in await db.OfficeHourRequests.Where(r => r.RuleId == row.RuleId && r.SlotStart == row.SlotStart && r.Id != row.Id && r.Status == OfficeHourRequestStatus.Requested).ToListAsync(ct))
                {
                    other.Status = OfficeHourRequestStatus.Declined;
                    other.DecidedAt = now;
                    other.DecisionReason = "Der Termin wurde inzwischen an eine andere Anfrage vergeben.";
                    notifier.Send(OfficeHourNotifier.Taken, $"{other.Id}", [other.RequesterId], other.Id, "/office-hours");
                }

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    throw ApiException.Conflict("Dieser Termin ist gerade von jemand anderem bestätigt worden.");
                }

                return Answer.NoContent();
            })
            .RequireAuthorization();

        app.MapPost("/api/office-hours/team/requests/{id:guid}/decline", async (Guid id, DecideOfficeHourRequest request, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                // A reason is optional (the person is told either way).
                if (request.Reason is { } text && text.Trim().Length > 500)
                {
                    throw ApiException.Validation("reason", "Der Grund darf höchstens 500 Zeichen lang sein.");
                }

                var (row, _, _) = await FindForAnswerAsync(id, user, service, db, clock, ct);
                row.Status = OfficeHourRequestStatus.Declined;
                row.DecidedAt = clock.GetUtcNow();
                row.DecisionReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
                notifier.Send(OfficeHourNotifier.Declined, $"{row.Id}", [row.RequesterId], row.Id, "/office-hours");
                await db.SaveChangesAsync(ct);
                return Answer.NoContent();
            })
            .RequireAuthorization();

        // ---- away
        app.MapGet("/api/office-hours/away", async (ClaimsPrincipal user, PortalDbContext db, OfficeHourService service, TimeProvider clock, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var today = service.LocalDate(clock.GetUtcNow());
                var topics = await db.OfficeHourTopics.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
                var rows = await db.OfficeHourAway.AsNoTracking().Where(a => a.EmployeeId == me && a.To >= today).OrderBy(a => a.From).ToListAsync(ct);
                return Answer.Ok(rows.Select(a => new OfficeHourAwayDto(a.Id, a.EmployeeId, string.Empty, a.From, a.To, a.TopicId, a.TopicId is { } t ? topics.GetValueOrDefault(t) : null)));
            })
            .RequireAuthorization();

        app.MapPost("/api/office-hours/away", async (SaveOfficeHourAwayRequest request, ClaimsPrincipal user, OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                if (!await IsInAnyTeamAsync(me, service, db, ct))
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
                }

                var validator = new Validator();
                if (request.From is null)
                {
                    validator.Add("from", Validator.Required);
                }

                if (request.To is null)
                {
                    validator.Add("to", Validator.Required);
                }
                else if (request.From is { } f && request.To < f)
                {
                    validator.Add("to", "Das Ende liegt vor dem Beginn.");
                }

                validator.ThrowIfInvalid();
                if (request.TopicId is { } topicId && !await db.OfficeHourTopics.AnyAsync(t => t.Id == topicId, ct))
                {
                    throw ApiException.Validation("topicId", "Diesen Themenbereich gibt es nicht.");
                }

                var row = new OfficeHourAwayRecord { EmployeeId = me, From = request.From!.Value, To = request.To!.Value, TopicId = request.TopicId };
                db.OfficeHourAway.Add(row);
                await db.SaveChangesAsync(ct);
                await ReevaluateAsync(service, notifier, db, clock, null, ct);
                return Answer.Created(new { id = row.Id });
            })
            .RequireAuthorization();

        app.MapDelete("/api/office-hours/away/{id:guid}", async (Guid id, ClaimsPrincipal user, PortalDbContext db, CancellationToken ct) =>
            {
                var me = user.EmployeeIdOrEmpty();
                var deleted = await db.OfficeHourAway.Where(a => a.Id == id && a.EmployeeId == me).ExecuteDeleteAsync(ct);
                return deleted == 0 ? throw ApiException.NotFound() : Answer.NoContent();
            })
            .RequireAuthorization();
    }

    // ------------------------------------------------------------------ helpers
    private static async Task<bool> IsInAnyTeamAsync(Guid me, OfficeHourService service, PortalDbContext db, CancellationToken ct)
    {
        foreach (var department in await db.OfficeHourDepartments.AsNoTracking().Where(d => d.IsActive).ToListAsync(ct))
        {
            if ((await service.TeamAsync(department, ct)).Contains(me))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The department if the person is in its team: unknown = 404, not in the team = 403.</summary>
    private static async Task<OfficeHourDepartmentRecord> EnsureTeamAsync(Guid departmentId, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, CancellationToken ct)
    {
        var department = await db.OfficeHourDepartments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId && d.IsActive, ct) ?? throw ApiException.NotFound();
        if (!(await service.TeamAsync(department, ct)).Contains(user.EmployeeIdOrEmpty()))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
        }

        return department;
    }

    private static async Task<(OfficeHourDepartmentRecord Department, OfficeHourTopicRecord Topic)> FindOfferAsync(Guid departmentId, Guid topicId, PortalDbContext db, CancellationToken ct)
    {
        var department = await db.OfficeHourDepartments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId && d.IsActive, ct) ?? throw ApiException.NotFound();
        var topic = await db.OfficeHourTopics.AsNoTracking().FirstOrDefaultAsync(t => t.Id == topicId && t.DepartmentId == departmentId && t.IsActive, ct) ?? throw ApiException.NotFound();
        return (department, topic);
    }

    /// <summary>A request the person may answer: in the team and responsible for the topic; open, and the appointment still ahead.</summary>
    private static async Task<(OfficeHourRequestRecord Row, OfficeHourDepartmentRecord Department, OfficeHourTopicRecord Topic)> FindForAnswerAsync(
        Guid id, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var row = await db.OfficeHourRequests.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw ApiException.NotFound();
        var department = await EnsureTeamAsync(row.DepartmentId, user, service, db, ct);
        var topic = await db.OfficeHourTopics.AsNoTracking().FirstAsync(t => t.Id == row.TopicId, ct);
        if (!(await service.ResponsibleAsync(department, topic, ct)).Contains(user.EmployeeIdOrEmpty()))
        {
            throw new ApiException(StatusCodes.Status403Forbidden, EnvelopeAuthorizationResultHandler.Message("manage"));
        }

        if (row.Status != OfficeHourRequestStatus.Requested)
        {
            throw ApiException.Conflict("Diese Anfrage ist schon beantwortet.");
        }

        if (row.SlotStart <= clock.GetUtcNow())
        {
            throw ApiException.Conflict("Der Termin liegt in der Vergangenheit.");
        }

        return (row, department, topic);
    }

    private static async Task<List<OfficeHourTeamRequestDto>> TeamRequestsAsync(
        OfficeHourDepartmentRecord department, ClaimsPrincipal user, OfficeHourService service, PortalDbContext db,
        Func<OfficeHourRequestRecord, bool> filter, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var me = user.EmployeeIdOrEmpty();
        var rows = (await db.OfficeHourRequests.AsNoTracking().Where(r => r.DepartmentId == department.Id).OrderBy(r => r.SlotStart).ToListAsync(ct)).Where(filter)
            .Where(r => (from is null || service.LocalDate(r.SlotStart) >= from) && (to is null || service.LocalDate(r.SlotStart) <= to)).ToList();
        var topics = await db.OfficeHourTopics.AsNoTracking().Include(t => t.Persons).Where(t => t.DepartmentId == department.Id).ToDictionaryAsync(t => t.Id, ct);
        var team = await service.TeamAsync(department, ct);
        var ids = rows.Select(r => r.RequesterId).Concat(rows.Select(r => r.ConfirmedBy ?? Guid.Empty)).Distinct().ToList();
        var names = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
        return [.. rows.Select(r =>
        {
            var topic = topics[r.TopicId];
            var answers = topic.Persons.Count == 0 ? team.Contains(me) : topic.Persons.Any(p => p.EmployeeId == me && team.Contains(me));
            return new OfficeHourTeamRequestDto(
                r.Id, r.TopicId, topic.Name, r.SlotStart, r.SlotEnd, r.Status.ToString().ToLowerInvariant(), r.RequesterId, names.GetValueOrDefault(r.RequesterId, string.Empty),
                r.Note, r.CallbackNumber, r.ConfirmedBy, r.ConfirmedBy is { } c ? names.GetValueOrDefault(c) : null, r.DecisionReason, answers && r.Status == OfficeHourRequestStatus.Requested);
        })];
    }

    private static async Task<OfficeHourRequestDto> ToRequestDtoAsync(OfficeHourRequestRecord row, PortalDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var department = await db.OfficeHourDepartments.AsNoTracking().FirstAsync(d => d.Id == row.DepartmentId, ct);
        var topic = await db.OfficeHourTopics.AsNoTracking().FirstAsync(t => t.Id == row.TopicId, ct);
        var by = row.ConfirmedBy is { } c ? await db.People.AsNoTracking().Where(p => p.EmployeeId == c).Select(p => p.Name).FirstOrDefaultAsync(ct) : null;
        var summary = $"Sprechstunde {department.Name}: {topic.Name}";
        return new OfficeHourRequestDto(
            row.Id, department.Id, department.Name, topic.Id, topic.Name, row.SlotStart, row.SlotEnd, row.Status.ToString().ToLowerInvariant(), by, row.DecisionReason, row.Note, row.CallbackNumber,
            row.Status is OfficeHourRequestStatus.Requested or OfficeHourRequestStatus.Confirmed && OfficeHourSlots.CanCancel(row.SlotStart, now),
            OfficeHourCalendar.OutlookLink(summary, "Telefonischer Termin. Das Team ruft zum Termin an.", row.SlotStart, row.SlotEnd));
    }

    private static async Task<List<OfficeHourDepartmentDto>> DepartmentsAsync(OfficeHourService service, PortalDbContext db, CancellationToken ct)
    {
        var departments = await db.OfficeHourDepartments.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct);
        var topics = await db.OfficeHourTopics.AsNoTracking().Include(t => t.Persons).OrderBy(t => t.Name).ToListAsync(ct);
        var ids = topics.SelectMany(t => t.Persons.Select(p => p.EmployeeId)).Distinct().ToList();
        var names = await db.People.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId, p => p.Name, ct);
        var result = new List<OfficeHourDepartmentDto>();
        foreach (var d in departments)
        {
            result.Add(new OfficeHourDepartmentDto(
                d.Id, d.Name, d.RoleName, d.IsActive, (await service.TeamAsync(d, ct)).Count,
                [.. topics.Where(t => t.DepartmentId == d.Id).Select(t => new OfficeHourTopicDto(t.Id, t.Name, t.IsActive, [.. t.Persons.Select(p => new OfficeHourPersonDto(p.EmployeeId, names.GetValueOrDefault(p.EmployeeId, string.Empty)))]))]));
        }

        return result;
    }

    /// <summary>Roles that fit (almost) everybody: a department of such a role would make all employees its team. Names as in Access (<c>Role.PublicUserName</c>, <c>Role.FormerEmployeeName</c>).</summary>
    private static readonly string[] EveryoneRoles = ["Public User", "Former Employee"];

    private static async Task<(string Name, string Role)> ValidDepartmentAsync(SaveOfficeHourDepartmentRequest request, Guid? except, PortalDbContext db, CancellationToken ct)
    {
        var validator = new Validator();
        validator.RequiredText("name", request.Name, 100);
        validator.RequiredText("roleName", request.RoleName, 100);
        validator.ThrowIfInvalid();
        var name = request.Name!.Trim();
        var role = request.RoleName!.Trim();
        if (EveryoneRoles.Contains(role))
        {
            // Everybody (or nobody who works here any more) has these roles: the "team" would be all employees.
            throw ApiException.Validation("roleName", "Diese Rolle haben alle Mitarbeitenden. Bitte eine Rolle des Teams wählen.");
        }

        if (!(await db.PersonRoles.AsNoTracking().ToListAsync(ct)).Any(r => r.Roles.Contains(role, StringComparer.Ordinal)))
        {
            throw ApiException.Validation("roleName", "Diese Rolle gibt es nicht oder niemand hat sie.");
        }

        if (await db.OfficeHourDepartments.AnyAsync(d => EF.Functions.ILike(d.Name, EscapeLike(name), "\\") && d.Id != except, ct))
        {
            throw ApiException.Conflict("Eine Abteilung mit diesem Namen gibt es schon.");
        }

        return (name, role);
    }

    private static async Task<string> ValidTopicAsync(SaveOfficeHourTopicRequest request, Guid departmentId, Guid? except, PortalDbContext db, CancellationToken ct)
    {
        var validator = new Validator();
        validator.RequiredText("name", request.Name, 100);
        if (request.PersonIds is null)
        {
            validator.Add("personIds", Validator.Required);
        }

        validator.ThrowIfInvalid();
        var name = request.Name!.Trim();
        var known = request.PersonIds!.Distinct().ToList();
        if (await db.People.CountAsync(p => known.Contains(p.EmployeeId), ct) != known.Count)
        {
            throw ApiException.Validation("personIds", "Mindestens eine Person ist unbekannt.");
        }

        if (await db.OfficeHourTopics.AnyAsync(t => t.DepartmentId == departmentId && EF.Functions.ILike(t.Name, EscapeLike(name), "\\") && t.Id != except, ct))
        {
            throw ApiException.Conflict("Diesen Themenbereich gibt es in der Abteilung schon.");
        }

        return name;
    }

    private static string EscapeLike(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static async Task ApplyRuleAsync(OfficeHourRuleRecord row, SaveOfficeHourRuleRequest request, PortalDbContext db, CancellationToken ct)
    {
        var validator = new Validator();
        TimeOnly start = default, end = default;
        if (request.TopicId is null)
        {
            validator.Add("topicId", Validator.Required);
        }

        if (request.StartDate is null)
        {
            validator.Add("startDate", Validator.Required);
        }

        if (!TimeOnly.TryParseExact(request.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
        {
            validator.Add("startTime", "Bitte eine Uhrzeit im Format HH:mm angeben.");
        }

        if (!TimeOnly.TryParseExact(request.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
        {
            validator.Add("endTime", "Bitte eine Uhrzeit im Format HH:mm angeben.");
        }

        var frequency = (request.Frequency?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "none" => RecurrenceFrequency.None,
            "daily" => RecurrenceFrequency.Daily,
            "weekly" => RecurrenceFrequency.Weekly,
            "monthly" => RecurrenceFrequency.Monthly,
            _ => (RecurrenceFrequency?)null,
        };
        if (frequency is null)
        {
            validator.Add("frequency", "Bitte einmalig, täglich, wöchentlich oder monatlich wählen.");
        }

        var mode = (request.Mode?.Trim().ToLowerInvariant()) switch
        {
            null or "" => MonthlyMode.None,
            "dayofmonth" => MonthlyMode.DayOfMonth,
            "nthweekday" => MonthlyMode.NthWeekday,
            "lastday" => MonthlyMode.LastDay,
            _ => (MonthlyMode?)null,
        };
        if (mode is null)
        {
            validator.Add("mode", "Unbekannte Art der monatlichen Wiederholung.");
        }

        validator.ThrowIfInvalid();
        var weekdays = (request.Weekdays ?? []).Where(d => d is >= 0 and <= 6).Select(d => (DayOfWeek)d).ToHashSet();
        var recurrence = new OfficeHourRecurrence(
            frequency!.Value, request.Interval ?? 1, frequency == RecurrenceFrequency.Weekly ? weekdays : null, mode!.Value, request.Day ?? 1, request.Nth ?? 1,
            request.Weekday is { } w && w is >= 0 and <= 6 ? (DayOfWeek)w : DayOfWeek.Monday, request.Until, request.Count);
        var problems = OfficeHourDates.Validate(recurrence, request.StartDate!.Value).Concat(OfficeHourSlots.ValidateWindow(start, end, request.SlotMinutes ?? 0)).ToList();
        if (problems.Count > 0)
        {
            throw ApiException.Validation([.. problems.Select(p => new ApiError(p.Field, p.Message))]);
        }

        if (!await db.OfficeHourTopics.AnyAsync(t => t.Id == request.TopicId && t.DepartmentId == row.DepartmentId && t.IsActive, ct))
        {
            throw ApiException.Validation("topicId", "Diesen Themenbereich gibt es in der Abteilung nicht.");
        }

        row.TopicId = request.TopicId!.Value;
        row.StartDate = request.StartDate.Value;
        row.StartTime = start;
        row.EndTime = end;
        row.SlotMinutes = request.SlotMinutes!.Value;
        row.Frequency = recurrence.Frequency;
        row.Interval = recurrence.Interval;
        row.WeekdayMask = weekdays.Aggregate(0, (mask, d) => mask | (1 << (int)d));
        row.Mode = recurrence.Mode;
        row.Day = recurrence.Day;
        row.Nth = recurrence.Nth;
        row.Weekday = recurrence.Weekday;
        row.Until = recurrence.Until;
        row.Count = recurrence.Count;
    }

    private static OfficeHourRuleDto ToRuleDto(OfficeHourRuleRecord r, string topic, string createdBy, IReadOnlyList<DateOnly> cancelled) => new(
        r.Id, r.TopicId, topic, createdBy, r.StartDate, r.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture), r.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture), r.SlotMinutes,
        r.Frequency.ToString().ToLowerInvariant(), r.Interval, [.. Enum.GetValues<DayOfWeek>().Where(d => (r.WeekdayMask & (1 << (int)d)) != 0).Select(d => (int)d)],
        r.Mode.ToString().ToLowerInvariant(), r.Day, r.Nth, (int)r.Weekday, r.Until, r.Count, r.IsActive, cancelled);

    /// <summary>
    /// After a change (a date or a rule cancelled, time off): open requests whose appointment is no longer possible are cancelled and the people told: the rule is
    /// gone or the date cancelled, nobody who answers the topic is in, or the person who confirmed is away.
    /// </summary>
    private static async Task ReevaluateAsync(OfficeHourService service, OfficeHourNotifier notifier, PortalDbContext db, TimeProvider clock, Guid? ruleId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var open = await db.OfficeHourRequests.Where(r => (r.Status == OfficeHourRequestStatus.Requested || r.Status == OfficeHourRequestStatus.Confirmed) && r.SlotStart > now && (ruleId == null || r.RuleId == ruleId)).ToListAsync(ct);
        foreach (var request in open)
        {
            var rule = await db.OfficeHourRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.RuleId, ct);
            var date = service.LocalDate(request.SlotStart);
            var gone = rule is null || !rule.IsActive || await db.OfficeHourCancelled.AnyAsync(c => c.RuleId == request.RuleId && c.Date == date, ct);
            if (!gone)
            {
                var department = await db.OfficeHourDepartments.AsNoTracking().FirstAsync(d => d.Id == request.DepartmentId, ct);
                var topic = await db.OfficeHourTopics.AsNoTracking().FirstAsync(t => t.Id == request.TopicId, ct);
                var present = await service.PresentAsync(department, topic, date, ct);
                gone = present.Count == 0 || (request.Status == OfficeHourRequestStatus.Confirmed && request.ConfirmedBy is { } by && !present.Contains(by));
            }

            if (gone)
            {
                request.Status = OfficeHourRequestStatus.Cancelled;
                request.DecidedAt = now;
                request.DecisionReason = "Der Termin entfällt.";
                notifier.Send(OfficeHourNotifier.CancelledByTeam, $"{request.Id}", [request.RequesterId], request.Id, "/office-hours");
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
