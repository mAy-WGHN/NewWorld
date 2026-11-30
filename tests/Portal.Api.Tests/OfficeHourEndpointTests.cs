using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.OfficeHours;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// Office hours (decision 54): departments linked to a role, topics with persons who answer them, rules like in a calendar, requests (no promise) that the team
/// confirms or declines, time off, cancelling, reminders and the calendar file. The clock is Friday 2026-10-23, 12:00 UTC; the first Tuesday is 27 October
/// (CET, 13:00 local = 12:00 UTC, 20 minute slots).
/// </summary>
public sealed class OfficeHourEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset FirstSlot = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body = null, HttpStatusCode? expected = null)
    {
        using var response = await api.SendAsync(method, url, person, body);
        if (expected is { } status)
        {
            response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        }

        return response.StatusCode is HttpStatusCode.NoContent || !response.IsSuccessStatusCode ? default : await DataAsync(response);
    }

    private static async Task HasRoleAsync(PortalApi api, Guid person, string role) =>
        await api.DeliverAsync(new Access.Contracts.PermissionsChanged(Guid.NewGuid(), Guid.NewGuid(), Start, person, 1, [], [], [], [role], []));

    private sealed record Setup(PortalApi Api, Guid Department, Guid Urlaub, Guid Datenschutz, Guid Rule);

    /// <summary>
    /// HR team (role "Personalabteilung"): Ben and It; Revisor is in another department's role. Topic "Urlaub" is answered by the whole team, "Datenschutz" only by Ben.
    /// A weekly rule: Tuesdays 13:00 to 14:00 for "Urlaub" (three slots of 20 minutes). Erika may ask.
    /// </summary>
    private async Task<Setup> StartUpAsync(bool withRule = true)
    {
        var api = await StartAsync(postgres);
        await HasRoleAsync(api, Ben, "Personalabteilung");
        await HasRoleAsync(api, It, "Personalabteilung");
        await HasRoleAsync(api, Revisor, "Revision");
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.OfficeHoursRequestOwn));
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.OfficeHoursRequestOwn));

        var department = (await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = "Personal", roleName = "Personalabteilung" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var topics = (await SendAsync(api, HttpMethod.Post, $"/api/office-hours/admin/departments/{department}/topics", Hanna, new { name = "Urlaub", personIds = new List<Guid>() }, HttpStatusCode.Created));
        var privacy = (await SendAsync(api, HttpMethod.Post, $"/api/office-hours/admin/departments/{department}/topics", Hanna, new { name = "Datenschutz", personIds = new List<Guid> { Ben } }, HttpStatusCode.Created));
        Guid TopicId(JsonElement departmentJson, string name) => departmentJson.GetProperty("topics").EnumerateArray().Single(t => t.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
        var urlaub = TopicId(topics, "Urlaub");
        var datenschutz = TopicId(privacy, "Datenschutz");
        var rule = withRule ? await RuleAsync(api, department, urlaub) : Guid.Empty;
        return new Setup(api, department, urlaub, datenschutz, rule);
    }

    private static async Task<Guid> RuleAsync(PortalApi api, Guid department, Guid topic, object? changes = null)
    {
        var body = changes ?? new { topicId = topic, startDate = "2026-10-27", startTime = "13:00", endTime = "14:00", slotMinutes = 20, frequency = "weekly", interval = 1, weekdays = new List<int> { 2 } };
        return (await SendAsync(api, HttpMethod.Post, $"/api/office-hours/team/{department}/rules", Ben, body, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static async Task<List<JsonElement>> SlotsAsync(PortalApi api, Setup s, Guid topic, string from, string to, Guid? person = null) =>
        [.. (await SendAsync(api, HttpMethod.Get, $"/api/office-hours/slots?departmentId={s.Department}&topicId={topic}&from={from}&to={to}", person ?? Erika, expected: HttpStatusCode.OK)).EnumerateArray()];

    private static object AskBody(Setup s, DateTimeOffset start, Guid? topic = null, string note = "Wie viele Urlaubstage habe ich noch?", string callback = "0821 123456", Guid? rule = null) =>
        new { departmentId = s.Department, topicId = topic ?? s.Urlaub, ruleId = rule ?? s.Rule, start, note, callbackNumber = callback };

    private static async Task<Guid> AskAsync(Setup s, DateTimeOffset start, Guid? by = null, Guid? topic = null, Guid? rule = null) =>
        (await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", by ?? Erika, AskBody(s, start, topic, rule: rule), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static async Task<List<SendNotification>> SentAsync(PortalApi api) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey.StartsWith("portal.officehours-", StringComparison.Ordinal))];

    private static async Task<List<SendNotification>> OfAsync(PortalApi api, string template) => [.. (await SentAsync(api)).Where(n => n.TemplateKey == template)];

    // ------------------------------------------------------------------ administration

    [Fact]
    public async Task The_administration_creates_departments_for_a_role_and_nobody_else_does()
    {
        var api = await StartAsync(postgres);
        await HasRoleAsync(api, Ben, "Personalabteilung");

        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Erika, new { name = "Personal", roleName = "Personalabteilung" }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", null, new { name = "Personal", roleName = "Personalabteilung" }, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = "Personal", roleName = "Gibt es nicht" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = " ", roleName = "Personalabteilung" }, HttpStatusCode.UnprocessableEntity);
        var created = await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = "Personal", roleName = "Personalabteilung" }, HttpStatusCode.Created);
        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = "personal", roleName = "Personalabteilung" }, HttpStatusCode.Conflict);

        created.GetProperty("teamSize").GetInt32().ShouldBe(1);
        created.GetProperty("topics").EnumerateArray().Single().GetProperty("name").GetString().ShouldBe("Allgemein"); // every department has a topic to ask about
        var roles = await SendAsync(api, HttpMethod.Get, "/api/office-hours/admin/roles", Hanna, expected: HttpStatusCode.OK);
        roles.EnumerateArray().Select(r => r.GetProperty("name").GetString()).ShouldContain("Personalabteilung");
    }

    [Fact]
    public async Task A_role_everybody_has_cannot_be_the_team_of_a_department()
    {
        var api = await StartAsync(postgres);
        await HasRoleAsync(api, Ben, "Public User");
        await HasRoleAsync(api, It, "Former Employee");
        await HasRoleAsync(api, Revisor, "Personalabteilung");

        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = "Alle", roleName = "Public User" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/office-hours/admin/departments", Hanna, new { name = "Ehemalige", roleName = "Former Employee" }, HttpStatusCode.UnprocessableEntity);
        var roles = await SendAsync(api, HttpMethod.Get, "/api/office-hours/admin/roles", Hanna, expected: HttpStatusCode.OK);
        roles.EnumerateArray().Select(r => r.GetProperty("name").GetString()).ShouldBe(["Personalabteilung"]); // the list does not even offer them
    }

    [Fact]
    public async Task A_topic_has_a_unique_name_known_persons_and_can_be_changed()
    {
        var s = await StartUpAsync(withRule: false);

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/admin/departments/{s.Department}/topics", Hanna, new { name = "urlaub", personIds = new List<Guid>() }, HttpStatusCode.Conflict);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/admin/departments/{s.Department}/topics", Hanna, new { name = "Neu", personIds = new List<Guid> { Guid.NewGuid() } }, HttpStatusCode.UnprocessableEntity);
        var changed = await SendAsync(s.Api, HttpMethod.Put, $"/api/office-hours/admin/topics/{s.Datenschutz}", Hanna, new { name = "Datenschutz und Recht", isActive = true, personIds = new List<Guid> { Ben, It } }, HttpStatusCode.OK);

        var topic = changed.GetProperty("topics").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == s.Datenschutz);
        topic.GetProperty("name").GetString().ShouldBe("Datenschutz und Recht");
        topic.GetProperty("persons").GetArrayLength().ShouldBe(2);
        await SendAsync(s.Api, HttpMethod.Put, $"/api/office-hours/admin/topics/{Guid.NewGuid()}", Hanna, new { name = "x", personIds = new List<Guid>() }, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_administration_finds_people_for_the_topics_by_name()
    {
        var s = await StartUpAsync(withRule: false);

        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/admin/people?query=Beis", Hanna, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("name").GetString().ShouldBe("Ben Beispiel");
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/admin/people?query=B", Hanna, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0); // too short
        await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/admin/people?query=Beis", Erika, expected: HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ slots and requests

    [Fact]
    public async Task Everybody_sees_the_departments_and_the_free_slots_by_phone_with_the_lead_time()
    {
        var s = await StartUpAsync();

        var departments = await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/departments", Erika, expected: HttpStatusCode.OK);
        departments.EnumerateArray().Single().GetProperty("topics").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ShouldBe(["Allgemein", "Datenschutz", "Urlaub"]);
        await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/departments", Ben, expected: HttpStatusCode.Forbidden); // no right to ask: only people who may ask see the offers
        await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/departments", null, expected: HttpStatusCode.Unauthorized);

        var slots = await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-23", "2026-11-04");
        slots.Select(x => x.GetProperty("start").GetDateTimeOffset()).ToList().Count.ShouldBe(6); // Tuesday 27 October and 3 November, three slots each
        slots[0].GetProperty("start").GetDateTimeOffset().ShouldBe(FirstSlot);
        slots[1].GetProperty("start").GetDateTimeOffset().ShouldBe(FirstSlot.AddMinutes(20));
        slots[0].GetProperty("requestedByMe").GetBoolean().ShouldBeFalse();
        s.Api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(new DateTimeOffset(2026, 10, 26, 13, 0, 0, TimeSpan.Zero)); // less than 24 hours before all three slots
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-26", "2026-10-28")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_request_needs_a_note_and_a_callback_number_and_is_a_request_not_a_promise()
    {
        var s = await StartUpAsync();

        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Erika, AskBody(s, FirstSlot, note: " "), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Erika, AskBody(s, FirstSlot, callback: ""), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Erika, AskBody(s, FirstSlot, callback: "rufen Sie mich an"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Erika, AskBody(s, FirstSlot.AddMinutes(5)), HttpStatusCode.Conflict); // not a slot
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Ben, AskBody(s, FirstSlot), HttpStatusCode.Forbidden); // no right
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", null, AskBody(s, FirstSlot), HttpStatusCode.Unauthorized);

        var made = await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Erika, AskBody(s, FirstSlot), HttpStatusCode.Created);

        made.GetProperty("status").GetString().ShouldBe("requested"); // "Angefragt", never "gebucht"
        made.GetProperty("canCancel").GetBoolean().ShouldBeTrue();
        made.GetProperty("outlookLink").GetString().ShouldStartWith("https://outlook.office.com/");
        var team = (await OfAsync(s.Api, OfficeHourNotifier.Requested)).Single();
        team.RecipientEmployeeIds.ShouldBe([Ben, It], ignoreOrder: true);
        team.Data.ShouldBeEmpty(); // no topic, note or number in a notification
        team.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push]);
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-27", "2026-10-27")).First().GetProperty("requestedByMe").GetBoolean().ShouldBeTrue();
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/requests", Erika, AskBody(s, FirstSlot), HttpStatusCode.Conflict); // the same again: overlapping
    }

    [Fact]
    public async Task Only_the_team_sees_the_note_and_the_number_and_the_person_who_asked()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);

        var requests = await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/requests", It, expected: HttpStatusCode.OK);
        var row = requests.EnumerateArray().Single();
        row.GetProperty("requesterName").GetString().ShouldBe("Erika Mustermann");
        row.GetProperty("note").GetString().ShouldBe("Wie viele Urlaubstage habe ich noch?");
        row.GetProperty("callbackNumber").GetString().ShouldBe("0821 123456");
        await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/requests", Revisor, expected: HttpStatusCode.Forbidden); // another department
        await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/calendar", Erika, expected: HttpStatusCode.Forbidden);
        var mine = await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK);
        mine.EnumerateArray().Single().GetProperty("id").GetGuid().ShouldBe(id);
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Revisor, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0);
    }

    // ------------------------------------------------------------------ answering

    [Fact]
    public async Task Confirming_makes_the_person_responsible_tells_the_requester_and_takes_the_slot_from_the_others()
    {
        var s = await StartUpAsync();
        s.Api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.OfficeHoursRequestOwn));
        var first = await AskAsync(s, FirstSlot);
        var second = await AskAsync(s, FirstSlot, by: Revisor);

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{first}/confirm", Revisor, expected: HttpStatusCode.Forbidden); // not in the team
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{first}/confirm", It, expected: HttpStatusCode.NoContent);

        var calendar = await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/calendar?from=2026-10-27&to=2026-10-27", Ben, expected: HttpStatusCode.OK);
        var appointment = calendar.GetProperty("requests").EnumerateArray().Single(r => r.GetProperty("status").GetString() == "confirmed");
        appointment.GetProperty("confirmedByName").GetString().ShouldBe("Ingo IT"); // the whole team sees who confirmed
        appointment.GetProperty("requesterName").GetString().ShouldBe("Erika Mustermann");
        calendar.GetProperty("requests").EnumerateArray().Any(r => r.GetProperty("status").GetString() == "declined").ShouldBeFalse(); // the others leave the calendar

        (await OfAsync(s.Api, OfficeHourNotifier.Confirmed)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
        (await OfAsync(s.Api, OfficeHourNotifier.Taken)).Single().RecipientEmployeeIds.ShouldBe([Revisor]);
        var secondMine = (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Revisor, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        secondMine.GetProperty("status").GetString().ShouldBe("declined");
        secondMine.GetProperty("id").GetGuid().ShouldBe(second);
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-27", "2026-10-27")).Select(x => x.GetProperty("start").GetDateTimeOffset()).ShouldNotContain(FirstSlot);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{first}/confirm", Ben, expected: HttpStatusCode.Conflict); // answered already
    }

    [Fact]
    public async Task The_team_sees_the_days_of_its_office_hours_with_cancelled_days_and_requests_and_others_are_refused()
    {
        var s = await StartUpAsync();
        await AskAsync(s, FirstSlot);

        var days = await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/occurrences?from=2026-10-26&to=2026-11-30", Ben, expected: HttpStatusCode.OK);

        var list = days.EnumerateArray().ToList();
        list.ShouldNotBeEmpty();
        list.Select(o => o.GetProperty("date").GetString()).ShouldBe(list.Select(o => o.GetProperty("date").GetString()).Order().ToList()); // sorted
        list.Single(o => o.GetProperty("date").GetString() == "2026-10-27").GetProperty("requested").GetInt32().ShouldBe(1);
        await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/occurrences?from=2026-10-26&to=2027-06-30", Ben, expected: HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/occurrences?from=2026-10-26&to=2026-11-30", Erika, expected: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_confirmed_appointment_is_listed_for_the_requester_and_for_the_person_who_confirmed_it_only()
    {
        var s = await StartUpAsync();
        var first = await AskAsync(s, FirstSlot);

        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/upcoming", Erika, expected: HttpStatusCode.OK)).EnumerateArray().ShouldBeEmpty(); // only a request so far
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{first}/confirm", It, expected: HttpStatusCode.NoContent);

        var asked = (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/upcoming", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        asked.GetProperty("id").GetGuid().ShouldBe(first);
        asked.GetProperty("role").GetString().ShouldBe("requester");
        asked.GetProperty("otherName").GetString().ShouldBe("Ingo IT");
        var confirmed = (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/upcoming", It, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        confirmed.GetProperty("role").GetString().ShouldBe("confirmer");
        confirmed.GetProperty("otherName").GetString().ShouldBe("Erika Mustermann");
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/upcoming", Ben, expected: HttpStatusCode.OK)).EnumerateArray().ShouldBeEmpty(); // a colleague of the team who did not confirm it
    }

    [Fact]
    public async Task A_topic_with_persons_is_answered_by_them_only()
    {
        var s = await StartUpAsync();
        var privacyRule = await RuleAsync(s.Api, s.Department, s.Datenschutz);
        var id = await AskAsync(s, FirstSlot, topic: s.Datenschutz, rule: privacyRule);

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/confirm", It, expected: HttpStatusCode.Forbidden); // It is in the team, but Ben answers data protection
        (await OfAsync(s.Api, OfficeHourNotifier.Requested)).Single().RecipientEmployeeIds.ShouldBe([Ben]);
        var forIt = await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/requests", It, expected: HttpStatusCode.OK);
        forIt.EnumerateArray().Single().GetProperty("canAnswer").GetBoolean().ShouldBeFalse(); // the team sees it, but cannot answer
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/confirm", Ben, expected: HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Declining_without_any_reason_works()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/decline", Ben, new { }, HttpStatusCode.NoContent);

        var mine = (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("status").GetString().ShouldBe("declined");
        mine.GetProperty("decisionReason").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        (await OfAsync(s.Api, OfficeHourNotifier.Declined)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
    }

    [Fact]
    public async Task Declining_needs_no_reason_and_tells_the_requester()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/decline", Ben, new { reason = new string('x', 501) }, HttpStatusCode.UnprocessableEntity); // too long
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/decline", Ben, new { reason = "Bitte an das Datenschutzteam wenden." }, HttpStatusCode.NoContent);

        var mine = (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("status").GetString().ShouldBe("declined");
        mine.GetProperty("decisionReason").GetString().ShouldBe("Bitte an das Datenschutzteam wenden.");
        (await OfAsync(s.Api, OfficeHourNotifier.Declined)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-27", "2026-10-27")).Count.ShouldBe(3); // the slot is free again
    }

    // ------------------------------------------------------------------ cancelling

    [Fact]
    public async Task The_requester_cancels_until_24_hours_before_and_the_team_at_any_time()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/confirm", It, expected: HttpStatusCode.NoContent);
        var other = await AskAsync(s, FirstSlot.AddMinutes(20));
        var clock = s.Api.Services.GetRequiredService<FakeTimeProvider>();

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/requests/{id}/cancel", Revisor, new { }, HttpStatusCode.NotFound); // a stranger does not even see it
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/requests/{other}/cancel", Erika, new { }, HttpStatusCode.NoContent); // days ahead: the requester may
        (await OfAsync(s.Api, OfficeHourNotifier.CancelledByRequester)).Single().RecipientEmployeeIds.ShouldBe([Ben, It], ignoreOrder: true); // not confirmed yet: the team
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/requests/{other}/cancel", Erika, new { }, HttpStatusCode.Conflict); // not open any more
        clock.SetUtcNow(FirstSlot.AddHours(-23));
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/requests/{id}/cancel", Erika, new { }, HttpStatusCode.Conflict); // too late for the requester
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/requests/{id}/cancel", It, new { reason = "Ich bin krank." }, HttpStatusCode.NoContent); // the team may

        (await OfAsync(s.Api, OfficeHourNotifier.CancelledByTeam)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
        var mine = (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK)).EnumerateArray().First(r => r.GetProperty("id").GetGuid() == id);
        mine.GetProperty("status").GetString().ShouldBe("cancelled");
        mine.GetProperty("decisionReason").GetString().ShouldBe("Ich bin krank.");
    }

    // ------------------------------------------------------------------ rules, dates and time off

    [Fact]
    public async Task A_rule_needs_a_window_a_repetition_and_a_topic_of_the_department()
    {
        var s = await StartUpAsync(withRule: false);
        object Rule(string start = "13:00", string end = "14:00", int slot = 20, string frequency = "weekly", List<int>? weekdays = null, Guid? topic = null) =>
            new { topicId = topic ?? s.Urlaub, startDate = "2026-10-27", startTime = start, endTime = end, slotMinutes = slot, frequency, interval = 1, weekdays = weekdays ?? [2] };

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(end: "12:00"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(slot: 2), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(start: "mittags"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(weekdays: []), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(frequency: "jährlich"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(topic: Guid.NewGuid()), HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Erika, Rule(), HttpStatusCode.Forbidden); // not in the team
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules", Ben, Rule(), HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_monthly_rule_on_the_second_tuesday_yields_those_dates()
    {
        var s = await StartUpAsync(withRule: false);
        var monthly = new { topicId = s.Urlaub, startDate = "2026-11-01", startTime = "10:00", endTime = "10:40", slotMinutes = 20, frequency = "monthly", interval = 1, mode = "nthweekday", nth = 2, weekday = 2 };
        await RuleAsync(s.Api, s.Department, s.Urlaub, monthly);

        var slots = await SlotsAsync(s.Api, s, s.Urlaub, "2026-11-01", "2026-12-30"); // slots can be asked for 60 days ahead: January is not open yet

        slots.Select(x => x.GetProperty("start").GetDateTimeOffset().UtcDateTime.Date).Distinct().ShouldBe([new DateTime(2026, 11, 10), new DateTime(2026, 12, 8)]);
    }

    [Fact]
    public async Task One_date_can_be_cancelled_and_restored_without_touching_the_rule_and_open_requests_for_it_are_cancelled()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);

        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules/{s.Rule}/cancel-date", Ben, new { date = "2026-10-28" }, HttpStatusCode.UnprocessableEntity); // no sitting on that day
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/{s.Department}/rules/{s.Rule}/cancel-date", Ben, new { date = "2026-10-27" }, HttpStatusCode.NoContent);

        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-27", "2026-11-04")).Select(x => x.GetProperty("start").GetDateTimeOffset().UtcDateTime.Date).Distinct().ShouldBe([new DateTime(2026, 11, 3)]);
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("status").GetString().ShouldBe("cancelled");
        (await OfAsync(s.Api, OfficeHourNotifier.CancelledByTeam)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
        var rules = await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/rules", It, expected: HttpStatusCode.OK);
        rules.EnumerateArray().Single().GetProperty("cancelledDates").EnumerateArray().Select(d => d.GetString()).ShouldBe(["2026-10-27"]);

        await SendAsync(s.Api, HttpMethod.Delete, $"/api/office-hours/team/{s.Department}/rules/{s.Rule}/cancel-date/2026-10-27", Ben, expected: HttpStatusCode.NoContent);
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-27", "2026-10-27")).Count.ShouldBe(3);
        id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Time_off_for_one_topic_removes_the_slots_of_that_topic_only_and_cancels_what_the_person_had_confirmed()
    {
        var s = await StartUpAsync();
        var privacyRule = await RuleAsync(s.Api, s.Department, s.Datenschutz); // only Ben answers data protection
        var privacy = await AskAsync(s, FirstSlot, topic: s.Datenschutz, rule: privacyRule);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{privacy}/confirm", Ben, expected: HttpStatusCode.NoContent);

        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Ben, new { from = "2026-10-26", to = "2026-10-30", topicId = s.Datenschutz }, HttpStatusCode.Created);

        (await SlotsAsync(s.Api, s, s.Datenschutz, "2026-10-26", "2026-10-30")).ShouldBeEmpty(); // Ben is the only one who answers it
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-26", "2026-10-30")).Count.ShouldBe(3); // the other topic is not touched
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("status").GetString().ShouldBe("cancelled");
        (await OfAsync(s.Api, OfficeHourNotifier.CancelledByTeam)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
        (await SlotsAsync(s.Api, s, s.Datenschutz, "2026-11-03", "2026-11-03")).Count.ShouldBe(3); // the week after, the rule goes on
        var calendar = await SendAsync(s.Api, HttpMethod.Get, $"/api/office-hours/team/{s.Department}/calendar?from=2026-10-26&to=2026-10-30", It, expected: HttpStatusCode.OK);
        var away = calendar.GetProperty("away").EnumerateArray().Single();
        away.GetProperty("name").GetString().ShouldBe("Ben Beispiel"); // "Außer Haus" is visible to the team, with the topic
        away.GetProperty("topicName").GetString().ShouldBe("Datenschutz");
    }

    [Fact]
    public async Task Time_off_for_everything_of_the_only_answering_person_and_the_team_goes_on_with_others()
    {
        var s = await StartUpAsync();

        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Ben, new { from = "2026-10-26", to = "2026-10-30" }, HttpStatusCode.Created);
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-26", "2026-10-30")).Count.ShouldBe(3); // It is still in, the whole team answers "Urlaub"
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", It, new { from = "2026-10-27", to = "2026-10-27" }, HttpStatusCode.Created);
        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-26", "2026-10-30")).ShouldBeEmpty(); // now nobody is in on Tuesday
    }

    [Fact]
    public async Task Time_off_is_for_the_team_has_valid_days_and_can_be_taken_back_by_the_person_only()
    {
        var s = await StartUpAsync();

        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Erika, new { from = "2026-10-26", to = "2026-10-30" }, HttpStatusCode.Forbidden); // not in a team
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Ben, new { from = "2026-10-30", to = "2026-10-26" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Ben, new { from = "2026-10-26", to = "2026-10-30", topicId = Guid.NewGuid() }, HttpStatusCode.UnprocessableEntity);
        var id = (await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Ben, new { from = "2026-10-26", to = "2026-10-30" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/away", Ben, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(1);
        await SendAsync(s.Api, HttpMethod.Delete, $"/api/office-hours/away/{id}", It, expected: HttpStatusCode.NotFound); // not his
        await SendAsync(s.Api, HttpMethod.Delete, $"/api/office-hours/away/{id}", Ben, expected: HttpStatusCode.NoContent);
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/away", Ben, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Taking_a_rule_away_cancels_open_requests_for_it_and_the_slots_are_gone()
    {
        var s = await StartUpAsync();
        await AskAsync(s, FirstSlot);

        await SendAsync(s.Api, HttpMethod.Delete, $"/api/office-hours/team/{s.Department}/rules/{s.Rule}", Ben, expected: HttpStatusCode.NoContent);

        (await SlotsAsync(s.Api, s, s.Urlaub, "2026-10-26", "2026-11-30")).ShouldBeEmpty();
        (await SendAsync(s.Api, HttpMethod.Get, "/api/office-hours/my-requests", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("status").GetString().ShouldBe("cancelled");
        await SendAsync(s.Api, HttpMethod.Delete, $"/api/office-hours/team/{s.Department}/rules/{s.Rule}", Ben, expected: HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ calendar file

    [Fact]
    public async Task The_requester_and_the_team_get_a_calendar_file_and_nobody_else()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);

        using var file = await s.Api.SendAsync(HttpMethod.Get, $"/api/office-hours/requests/{id}/ics", Erika);
        file.StatusCode.ShouldBe(HttpStatusCode.OK);
        file.Content.Headers.ContentType!.MediaType.ShouldBe("text/calendar");
        var text = await file.Content.ReadAsStringAsync();
        text.ShouldContain("DTSTART:20261027T120000Z");
        text.ShouldContain("angefragt\\, noch nicht bestätigt"); // a request says so in the calendar, too
        text.ShouldNotContain("Urlaubstage"); // the note is not in the file
        using var team = await s.Api.SendAsync(HttpMethod.Get, $"/api/office-hours/requests/{id}/ics", Ben);
        team.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var stranger = await s.Api.SendAsync(HttpMethod.Get, $"/api/office-hours/requests/{id}/ics", Revisor);
        stranger.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ reminders

    private static OfficeHourBackgroundService Background(PortalApi api) => api.Services.GetServices<IHostedService>().OfType<OfficeHourBackgroundService>().Single();

    private static async Task RunAtAsync(PortalApi api, DateTimeOffset utc)
    {
        api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(utc);
        await Background(api).RunOnceAsync(CancellationToken.None);
    }

    [Fact]
    public async Task The_team_is_reminded_once_at_the_latest_48_hours_before_an_unanswered_request_and_not_after_the_answer()
    {
        var s = await StartUpAsync();
        var open = await AskAsync(s, FirstSlot);
        var answered = await AskAsync(s, FirstSlot.AddMinutes(20));
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{answered}/confirm", Ben, expected: HttpStatusCode.NoContent);

        await RunAtAsync(s.Api, FirstSlot.AddHours(-49));
        (await OfAsync(s.Api, OfficeHourNotifier.Unanswered)).ShouldBeEmpty();
        await RunAtAsync(s.Api, FirstSlot.AddHours(-47));
        await RunAtAsync(s.Api, FirstSlot.AddHours(-30));

        var reminder = (await OfAsync(s.Api, OfficeHourNotifier.Unanswered)).Single();
        reminder.RecipientEmployeeIds.ShouldBe([Ben, It], ignoreOrder: true);
        reminder.Data.ShouldBeEmpty();
        open.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task The_day_before_the_requester_and_the_one_who_confirmed_are_reminded_and_old_requests_are_deleted()
    {
        var s = await StartUpAsync();
        var id = await AskAsync(s, FirstSlot);
        await SendAsync(s.Api, HttpMethod.Post, $"/api/office-hours/team/requests/{id}/confirm", It, expected: HttpStatusCode.NoContent);

        await RunAtAsync(s.Api, new DateTimeOffset(2026, 10, 26, 6, 0, 0, TimeSpan.Zero)); // 07:00 local: too early
        (await OfAsync(s.Api, OfficeHourNotifier.DayBefore)).ShouldBeEmpty();
        await RunAtAsync(s.Api, new DateTimeOffset(2026, 10, 26, 8, 0, 0, TimeSpan.Zero));
        await RunAtAsync(s.Api, new DateTimeOffset(2026, 10, 26, 10, 0, 0, TimeSpan.Zero));
        (await OfAsync(s.Api, OfficeHourNotifier.DayBefore)).Single().RecipientEmployeeIds.ShouldBe([Erika, It], ignoreOrder: true);

        await RunAtAsync(s.Api, FirstSlot.AddDays(91));
        using var scope = s.Api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().OfficeHourRequests.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task The_erasure_of_a_person_removes_their_requests_time_off_and_place_as_topic_person()
    {
        var s = await StartUpAsync();
        await AskAsync(s, FirstSlot);
        await SendAsync(s.Api, HttpMethod.Post, "/api/office-hours/away", Ben, new { from = "2026-10-26", to = "2026-10-30" }, HttpStatusCode.Created);

        await s.Api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));
        await s.Api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Ben));

        using var scope = s.Api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.OfficeHourRequests.CountAsync()).ShouldBe(0);
        (await db.OfficeHourAway.CountAsync()).ShouldBe(0);
        (await db.OfficeHourTopicPersons.CountAsync()).ShouldBe(0);
    }
}
