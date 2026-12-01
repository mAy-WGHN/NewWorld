using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.ItChecks;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The monthly IT security check of the Head Office (decision 57). Ben, Rita and Erika take part (<c>itcheck:submit</c>), Ingo is the IT (<c>itcheck:manage</c>, also takes part),
/// Hanna is the administration (all privileges, so she takes part and is IT, too). The clock is Friday 2026-10-23, 12:00 UTC: the month is October, the default due day is the 10th (overdue).
/// </summary>
public sealed class ItCheckEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body = null, HttpStatusCode? expected = null)
    {
        using var response = await api.SendAsync(method, url, person, body);
        if (expected is { } status)
        {
            response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        }

        return response.StatusCode is HttpStatusCode.NoContent || !response.IsSuccessStatusCode ? default : await DataAsync(response);
    }

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        foreach (var person in new[] { Ben, Revisor, Erika })
        {
            api.Grant(person, TestGrant.Everywhere(PortalPrivileges.ItCheckSubmit));
        }

        api.Grant(It, TestGrant.Everywhere(PortalPrivileges.ItCheckSubmit), TestGrant.Everywhere(PortalPrivileges.ItCheckManage));
        return api;
    }

    private static async Task<Guid> UploadAsync(PortalApi api, Guid by, byte[]? content = null, string name = "scan.png")
    {
        using var response = await api.UploadFileAsync("/api/it-checks/screenshots", by, content ?? Png, name);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await DataAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ConfirmAsync(PortalApi api, Guid by, string scan = "clean", string updates = "uptodate", string? note = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var first = await UploadAsync(api, by);
        var second = await UploadAsync(api, by, name: "updates.png");
        return await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", by, new { scan, updates, note, scanImageId = first, updatesImageId = second }, expected);
    }

    private static async Task<List<SendNotification>> NotificationsAsync(PortalApi api, string template) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey == template)];

    private static async Task SetSettingsAsync(PortalApi api, bool enabled, int reminderDay = 1, int dueDay = 10) =>
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/settings", It, new { enabled, reminderDay, dueDay }, HttpStatusCode.OK);

    private static async Task<int> RemindersAsync(PortalApi api)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ItCheckService>().RunRemindersAsync(CancellationToken.None);
    }

    // ------------------------------------------------------------------ the person

    [Fact]
    public async Task A_person_who_has_not_confirmed_sees_the_month_as_open_and_after_the_due_day_as_overdue()
    {
        var api = await StartedAsync();

        var open = await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK);
        open.GetProperty("month").GetString().ShouldBe("2026-10");
        open.GetProperty("monthName").GetString().ShouldBe("Oktober 2026");
        open.GetProperty("status").GetString().ShouldBe("overdue"); // the 23rd is after the 10th
        open.GetProperty("dueOn").GetString().ShouldBe("2026-10-10");
        open.GetProperty("check").ValueKind.ShouldBe(JsonValueKind.Null);

        await SetSettingsAsync(api, enabled: false, reminderDay: 1, dueDay: 28); // the IT moves the due day
        (await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK)).GetProperty("status").GetString().ShouldBe("open");
    }

    [Fact]
    public async Task A_person_confirms_with_two_screenshots_and_the_default_answer_is_all_fine()
    {
        var api = await StartedAsync();

        var check = await ConfirmAsync(api, Erika);

        check.GetProperty("scan").GetString().ShouldBe("clean");
        check.GetProperty("updates").GetString().ShouldBe("uptodate");
        check.GetProperty("needsAttention").GetBoolean().ShouldBeFalse();
        check.GetProperty("review").GetString().ShouldBe("none");
        var mine = await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK);
        mine.GetProperty("status").GetString().ShouldBe("done");
        mine.GetProperty("check").GetProperty("scanImageId").GetGuid().ShouldNotBe(Guid.Empty);
        (await NotificationsAsync(api, "portal.itcheck-attention.it")).ShouldBeEmpty(); // nothing to look at
    }

    [Fact]
    public async Task A_confirmation_needs_both_results_both_screenshots_and_a_note_when_something_was_found()
    {
        var api = await StartedAsync();
        var first = await UploadAsync(api, Erika);
        var second = await UploadAsync(api, Erika);

        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "done", updates = "uptodate", scanImageId = first, updatesImageId = second }, HttpStatusCode.UnprocessableEntity); // not a choice
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "clean", updates = "uptodate", scanImageId = first }, HttpStatusCode.UnprocessableEntity); // one screenshot
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "threatfound", updates = "uptodate", scanImageId = first, updatesImageId = second }, HttpStatusCode.UnprocessableEntity); // no note
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "clean", updates = "problems", note = "  ", scanImageId = first, updatesImageId = second }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "clean", updates = "uptodate", scanImageId = first, updatesImageId = first }, HttpStatusCode.UnprocessableEntity); // the same file twice
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "clean", updates = "uptodate", scanImageId = first, updatesImageId = Guid.NewGuid() }, HttpStatusCode.UnprocessableEntity); // unknown
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Ben, new { scan = "clean", updates = "uptodate", scanImageId = first, updatesImageId = second }, HttpStatusCode.UnprocessableEntity); // somebody else's files
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Erika, new { scan = "clean", updates = "uptodate", scanImageId = first, updatesImageId = second }, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_real_images_are_accepted_as_screenshots_and_only_up_to_five_megabytes()
    {
        var api = await StartedAsync();

        using (var html = await api.UploadFileAsync("/api/it-checks/screenshots", Erika, Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>"), "scan.png"))
        {
            html.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity); // a name that says png does not make it one
        }

        using (var pdf = await api.UploadFileAsync("/api/it-checks/screenshots", Erika, Encoding.ASCII.GetBytes("%PDF-1.4"), "scan.pdf"))
        {
            pdf.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var empty = await api.UploadFileAsync("/api/it-checks/screenshots", Erika, [], "scan.png"))
        {
            empty.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var big = await api.UploadFileAsync("/api/it-checks/screenshots", Erika, [.. Png, .. new byte[5 * 1024 * 1024]], "scan.png"))
        {
            big.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        await UploadAsync(api, Erika, Png);
        await UploadAsync(api, Erika, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8], "scan.jpg");
    }

    [Fact]
    public async Task A_correction_in_the_same_month_replaces_the_confirmation_and_the_old_screenshots()
    {
        var api = await StartedAsync();
        var first = await ConfirmAsync(api, Erika);
        var oldImages = new[] { first.GetProperty("scanImageId").GetGuid(), first.GetProperty("updatesImageId").GetGuid() };

        var second = await ConfirmAsync(api, Erika, updates: "problems", note: "Treiber lässt sich nicht aktualisieren");

        second.GetProperty("id").GetGuid().ShouldBe(first.GetProperty("id").GetGuid()); // one per person and month
        second.GetProperty("updates").GetString().ShouldBe("problems");
        second.GetProperty("review").GetString().ShouldBe("open");
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.ItChecks.CountAsync()).ShouldBe(1);
        (await db.ItCheckImages.Select(i => i.Id).ToListAsync()).ShouldNotContain(oldImages[0]);
        Directory.GetFiles(api.ItCheckFolder).Length.ShouldBe(2); // the files of the first confirmation are gone
    }

    [Fact]
    public async Task A_screenshot_is_seen_by_its_owner_and_the_IT_only_and_a_used_one_cannot_be_taken_again()
    {
        var api = await StartedAsync();
        var check = await ConfirmAsync(api, Erika);
        var image = check.GetProperty("scanImageId").GetGuid();

        foreach (var (person, status) in new[] { (Erika, HttpStatusCode.OK), (It, HttpStatusCode.OK), (Hanna, HttpStatusCode.OK), (Ben, HttpStatusCode.NotFound) })
        {
            using var response = await api.SendAsync(HttpMethod.Get, $"/api/it-checks/images/{image}", person);
            response.StatusCode.ShouldBe(status);
            if (status == HttpStatusCode.OK)
            {
                response.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
                response.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
            }
        }

        using (var anonymous = await api.SendAsync(HttpMethod.Get, $"/api/it-checks/images/{image}", null))
        {
            anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // Ben cannot use Erika's file, and a file that is used cannot go into a second confirmation
        var own = await UploadAsync(api, Ben);
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Ben, new { scan = "clean", updates = "uptodate", scanImageId = image, updatesImageId = own }, HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task The_history_lists_earlier_months_and_a_person_without_the_right_sees_nothing_of_it()
    {
        var api = await StartedAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.ItChecks.Add(new ItCheckRecord { EmployeeId = Erika, Month = new DateOnly(2026, 9, 1), Scan = Portal.Core.ItChecks.ItScanResult.ThreatFound, Updates = Portal.Core.ItChecks.ItUpdateResult.UpToDate, SubmittedAt = Start.AddDays(-30), ScanImageId = Guid.NewGuid(), UpdatesImageId = Guid.NewGuid(), Review = Portal.Core.ItChecks.ItReviewState.Resolved });
            await db.SaveChangesAsync();
        }

        var mine = await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK);
        var history = mine.GetProperty("history").EnumerateArray().Single();
        history.GetProperty("month").GetString().ShouldBe("2026-09");
        history.GetProperty("monthName").GetString().ShouldBe("September 2026");
        history.GetProperty("needsAttention").GetBoolean().ShouldBeTrue();
        history.GetProperty("review").GetString().ShouldBe("resolved");

        await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Guid.Parse("00000000-0000-0000-0000-0000000000ee"), null, HttpStatusCode.Forbidden); // not a participant
        await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", null, null, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/me", Guid.Parse("00000000-0000-0000-0000-0000000000ee"), new { }, HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ attention and the IT

    [Fact]
    public async Task A_threat_or_a_problem_tells_the_IT_without_content_and_the_IT_marks_it_as_done()
    {
        var api = await StartedAsync();

        var check = await ConfirmAsync(api, Erika, scan: "threatfound", note: "Trojaner gefunden, Gerät vom Netz genommen");

        check.GetProperty("needsAttention").GetBoolean().ShouldBeTrue();
        check.GetProperty("review").GetString().ShouldBe("open");
        var told = (await NotificationsAsync(api, "portal.itcheck-attention.it")).Single();
        told.RecipientEmployeeIds.OrderBy(i => i).ToList().ShouldBe(new[] { It, Hanna }.OrderBy(i => i).ToList()); // the holders of itcheck:manage in the copy of the permissions
        told.Data.ShouldBeEmpty(); // no content
        told.DeepLink.ShouldBe("/it-check/manage");

        var id = check.GetProperty("id").GetGuid();
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/review", Erika, new { note = "ok" }, HttpStatusCode.Forbidden); // not the IT
        var resolved = await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/review", It, new { note = "Gerät neu aufgesetzt" }, HttpStatusCode.OK);
        resolved.GetProperty("review").GetString().ShouldBe("resolved");
        resolved.GetProperty("reviewNote").GetString().ShouldBe("Gerät neu aufgesetzt");
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/review", It, new { }, HttpStatusCode.Conflict); // done already
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{Guid.NewGuid()}/review", It, new { }, HttpStatusCode.NotFound);

        var fine = await ConfirmAsync(api, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{fine.GetProperty("id").GetGuid()}/review", It, new { }, HttpStatusCode.Conflict); // nothing to do
    }

    [Fact]
    public async Task The_IT_flags_an_entry_that_looked_fine_after_looking_at_the_screenshots_and_can_open_a_handled_one_again()
    {
        var api = await StartedAsync();
        var check = await ConfirmAsync(api, Erika); // the person says: all fine
        var id = check.GetProperty("id").GetGuid();
        check.GetProperty("needsAttention").GetBoolean().ShouldBeFalse();

        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", Erika, new { note = "x" }, HttpStatusCode.Forbidden); // not the IT
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", It, new { note = " " }, HttpStatusCode.UnprocessableEntity); // a note is needed
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", It, new { note = new string('x', 1001) }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{Guid.NewGuid()}/flag", It, new { note = "x" }, HttpStatusCode.NotFound);

        var flagged = await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", It, new { note = "Auf dem Screenshot steht eine Warnung von Defender" }, HttpStatusCode.OK);
        flagged.GetProperty("review").GetString().ShouldBe("open");
        flagged.GetProperty("reviewNote").GetString().ShouldBe("Auf dem Screenshot steht eine Warnung von Defender");
        flagged.GetProperty("needsAttention").GetBoolean().ShouldBeTrue(); // the person sees that the IT looks at it
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", It, new { note = "nochmal" }, HttpStatusCode.Conflict); // flagged already

        var row = (await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview", It, expected: HttpStatusCode.OK)).GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Erika Mustermann");
        row.GetProperty("state").GetString().ShouldBe("attention"); // in the list of the IT like a report of the person
        var mine = await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK);
        mine.GetProperty("check").GetProperty("review").GetString().ShouldBe("open");

        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/review", It, new { note = "Falsch positiv, Defender-Hinweis war veraltet" }, HttpStatusCode.OK);
        var again = await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", It, new { note = "Doch ein Problem: Treiber" }, HttpStatusCode.OK); // opened again
        again.GetProperty("review").GetString().ShouldBe("open");
        again.GetProperty("reviewNote").GetString().ShouldBe("Doch ein Problem: Treiber");
    }

    [Fact]
    public async Task The_statistic_of_the_check_shows_who_confirmed_but_never_a_result_a_note_or_a_screenshot()
    {
        var api = await StartedAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ItCheckReadReport)); // reads the statistic, does not take part
        await ConfirmAsync(api, Erika, scan: "threatfound", note: "Trojaner");
        await ConfirmAsync(api, Ben);

        await SendAsync(api, HttpMethod.Get, "/api/it-checks/statistics", null, expected: HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Get, "/api/it-checks/statistics", Erika, expected: HttpStatusCode.Forbidden); // takes part, may not read the statistic
        var statistics = await SendAsync(api, HttpMethod.Get, "/api/it-checks/statistics", Revisor, expected: HttpStatusCode.OK);

        statistics.GetProperty("counts").GetProperty("done").GetInt32().ShouldBe(2);
        statistics.GetProperty("counts").GetProperty("attention").GetInt32().ShouldBe(1); // the number, not the person
        var rows = statistics.GetProperty("rows").EnumerateArray().ToList();
        rows.Single(r => r.GetProperty("name").GetString() == "Erika Mustermann").GetProperty("state").GetString().ShouldBe("done");
        statistics.GetRawText().ShouldNotContain("Trojaner");
        statistics.GetRawText().ShouldNotContain("threatfound");
        statistics.GetRawText().ShouldNotContain("scan");
        (await SendAsync(api, HttpMethod.Get, "/api/it-checks/statistics", It, expected: HttpStatusCode.OK)).GetProperty("counts").GetProperty("participants").GetInt32().ShouldBeGreaterThan(0); // the IT, too
    }

    [Fact]
    public async Task The_monthly_report_is_for_the_IT_and_the_statistic_privilege_but_not_for_the_person_who_only_takes_part()
    {
        var api = await StartedAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.ItCheckReadReport));

        (await api.SendAsync(HttpMethod.Get, "/api/it-checks/report", Revisor)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await api.SendAsync(HttpMethod.Get, "/api/it-checks/report", It)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await api.SendAsync(HttpMethod.Get, "/api/it-checks/report", Erika)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Get, "/api/it-checks/overview", Revisor)).StatusCode.ShouldBe(HttpStatusCode.Forbidden); // the working list stays with the IT
    }

    [Fact]
    public async Task The_IT_edits_an_entry_in_any_direction_and_the_person_is_told_that_it_was_changed()
    {
        var api = await StartedAsync();
        var check = await ConfirmAsync(api, Erika, scan: "threatfound", note: "Trojaner"); // reported by the person
        var id = check.GetProperty("id").GetGuid();
        object Body(string scan = "threatfound", string updates = "uptodate", string? note = "Trojaner", string review = "open", string? reviewNote = null) => new { scan, updates, note, review, reviewNote };

        await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", Erika, Body(), HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{Guid.NewGuid()}", It, Body(), HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(review: "none"), HttpStatusCode.UnprocessableEntity); // a threat cannot be "no handling needed"
        await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(scan: "huh"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(review: "later"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(scan: "clean", review: "open", reviewNote: " "), HttpStatusCode.UnprocessableEntity); // opened by the IT: say why

        // a false alarm: the person said threat, the IT looked: all fine and handled
        var fixedByIt = await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(scan: "clean", review: "resolved", reviewNote: "Fehlalarm, Datei war ein Testvirus der IT"), HttpStatusCode.OK);
        fixedByIt.GetProperty("scan").GetString().ShouldBe("clean");
        fixedByIt.GetProperty("review").GetString().ShouldBe("resolved");
        fixedByIt.GetProperty("reviewNote").GetString().ShouldBe("Fehlalarm, Datei war ein Testvirus der IT");
        fixedByIt.GetProperty("editedByItAt").ValueKind.ShouldBe(JsonValueKind.String); // the results of the person were changed
        (await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK)).GetProperty("check").GetProperty("editedByItAt").ValueKind.ShouldBe(JsonValueKind.String);

        // the other way: all fine in the eyes of the IT again, no handling needed
        var reset = await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(scan: "clean", note: null, review: "none"), HttpStatusCode.OK);
        reset.GetProperty("review").GetString().ShouldBe("none");
        reset.GetProperty("reviewNote").ValueKind.ShouldBe(JsonValueKind.Null);
        reset.GetProperty("needsAttention").GetBoolean().ShouldBeFalse();
        var row = (await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview", It, expected: HttpStatusCode.OK)).GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Erika Mustermann");
        row.GetProperty("state").GetString().ShouldBe("done");

        // a problem that the person did not see: the IT sets the results and opens the entry
        var found = await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, Body(scan: "clean", updates: "problems", note: null, review: "open", reviewNote: "Update-Fehler im Screenshot"), HttpStatusCode.OK);
        found.GetProperty("updates").GetString().ShouldBe("problems");
        found.GetProperty("review").GetString().ShouldBe("open");
    }

    [Fact]
    public async Task Changing_only_the_state_does_not_say_that_the_person_words_were_changed()
    {
        var api = await StartedAsync();
        var id = (await ConfirmAsync(api, Erika)).GetProperty("id").GetGuid();

        var flagged = await SendAsync(api, HttpMethod.Put, $"/api/it-checks/{id}", It, new { scan = "clean", updates = "uptodate", note = (string?)null, review = "open", reviewNote = "Warnung" }, HttpStatusCode.OK);

        flagged.GetProperty("editedByItAt").ValueKind.ShouldBe(JsonValueKind.Null); // results and note are as the person confirmed them
        flagged.GetProperty("review").GetString().ShouldBe("open");
    }

    [Fact]
    public async Task A_flagged_entry_shows_in_the_report_as_needing_attention()
    {
        var api = await StartedAsync();
        var id = (await ConfirmAsync(api, Erika)).GetProperty("id").GetGuid();
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{id}/flag", It, new { note = "Warnung" }, HttpStatusCode.OK);

        using var response = await api.SendAsync(HttpMethod.Get, "/api/it-checks/report", It);

        var text = Encoding.ASCII.GetString(await response.Content.ReadAsByteArrayAsync());
        text.ShouldContain("markiert"); // the line of the summary wraps, so only a part of it is on one line
        text.ShouldContain("[Offen");
    }

    [Fact]
    public async Task A_correction_to_all_fine_clears_the_attention_and_a_new_report_tells_the_IT_again()
    {
        var api = await StartedAsync();
        await ConfirmAsync(api, Erika, updates: "problems", note: "Update schlägt fehl");
        (await NotificationsAsync(api, "portal.itcheck-attention.it")).Count.ShouldBe(1);

        var fixedCheck = await ConfirmAsync(api, Erika); // fixed and confirmed again
        fixedCheck.GetProperty("needsAttention").GetBoolean().ShouldBeFalse();
        fixedCheck.GetProperty("review").GetString().ShouldBe("none");
        (await NotificationsAsync(api, "portal.itcheck-attention.it")).Count.ShouldBe(1); // not told again

        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromMinutes(5));
        await ConfirmAsync(api, Erika, scan: "threatfound", note: "Wieder etwas gefunden");
        (await NotificationsAsync(api, "portal.itcheck-attention.it")).Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_overview_shows_everybody_with_the_state_and_the_counts_and_only_the_IT_sees_it()
    {
        var api = await StartedAsync();
        await ConfirmAsync(api, Erika);
        await ConfirmAsync(api, Ben, scan: "threatfound", note: "Fund");
        var rita = await ConfirmAsync(api, Revisor, updates: "problems", note: "Fehler");
        await SendAsync(api, HttpMethod.Post, $"/api/it-checks/{rita.GetProperty("id").GetGuid()}/review", It, new { note = "erledigt" }, HttpStatusCode.OK);

        var overview = await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview", It, expected: HttpStatusCode.OK);

        overview.GetProperty("month").GetString().ShouldBe("2026-10");
        overview.GetProperty("overdue").GetBoolean().ShouldBeTrue();
        var rows = overview.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("name").GetString()!, r => r);
        rows.Keys.OrderBy(k => k).ShouldBe(["Ben Beispiel", "Erika Mustermann", "Hanna Admin", "Ingo IT", "Rita Revisorin"]);
        rows["Erika Mustermann"].GetProperty("state").GetString().ShouldBe("done");
        rows["Ben Beispiel"].GetProperty("state").GetString().ShouldBe("attention");
        rows["Ben Beispiel"].GetProperty("note").GetString().ShouldBe("Fund");
        rows["Rita Revisorin"].GetProperty("state").GetString().ShouldBe("resolved");
        rows["Ingo IT"].GetProperty("state").GetString().ShouldBe("overdue"); // has not confirmed, the due day has passed
        var counts = overview.GetProperty("counts");
        counts.GetProperty("participants").GetInt32().ShouldBe(5);
        counts.GetProperty("done").GetInt32().ShouldBe(3);
        counts.GetProperty("open").GetInt32().ShouldBe(2); // Ingo and Hanna
        counts.GetProperty("overdue").GetInt32().ShouldBe(2);
        counts.GetProperty("attention").GetInt32().ShouldBe(1);
        counts.GetProperty("resolved").GetInt32().ShouldBe(1);

        await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview", Erika, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview?month=2026-13", It, null, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview?month=2026-11", It, null, HttpStatusCode.UnprocessableEntity); // not begun
        (await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview?month=2026-09", It, expected: HttpStatusCode.OK)).GetProperty("counts").GetProperty("done").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task People_who_have_left_do_not_count_as_participants_but_their_confirmation_stays()
    {
        var api = await StartedAsync();
        await ConfirmAsync(api, Revisor);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Revisor)).ExitDate = new DateOnly(2026, 10, 20);
            (await db.People.SingleAsync(p => p.EmployeeId == Ben)).ExitDate = new DateOnly(2026, 10, 1);
            await db.SaveChangesAsync();
        }

        var names = (await SendAsync(api, HttpMethod.Get, "/api/it-checks/overview", It, expected: HttpStatusCode.OK)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();

        names.ShouldNotContain("Ben Beispiel"); // left, never confirmed
        names.ShouldContain("Rita Revisorin"); // left, but confirmed that month
    }

    // ------------------------------------------------------------------ settings, reminders, report

    [Fact]
    public async Task The_IT_sets_the_reminder_days_and_nobody_else_does()
    {
        var api = await StartedAsync();

        var defaults = await SendAsync(api, HttpMethod.Get, "/api/it-checks/settings", It, expected: HttpStatusCode.OK);
        defaults.GetProperty("enabled").GetBoolean().ShouldBeFalse(); // everything automatic is off until the IT switches it on
        defaults.GetProperty("reminderDay").GetInt32().ShouldBe(1);
        defaults.GetProperty("dueDay").GetInt32().ShouldBe(10);

        await SendAsync(api, HttpMethod.Put, "/api/it-checks/settings", Erika, new { enabled = true, reminderDay = 1, dueDay = 10 }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/settings", It, new { enabled = true, reminderDay = 0, dueDay = 10 }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/settings", It, new { enabled = true, reminderDay = 5, dueDay = 29 }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, "/api/it-checks/settings", It, new { enabled = true, reminderDay = 12, dueDay = 5 }, HttpStatusCode.UnprocessableEntity);
        var saved = await SendAsync(api, HttpMethod.Put, "/api/it-checks/settings", It, new { enabled = true, reminderDay = 2, dueDay = 15 }, HttpStatusCode.OK);
        saved.GetProperty("dueDay").GetInt32().ShouldBe(15);
        (await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK)).GetProperty("dueOn").GetString().ShouldBe("2026-10-15");
        (await SendAsync(api, HttpMethod.Get, "/api/it-checks/me", Erika, expected: HttpStatusCode.OK)).GetProperty("remindersEnabled").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Reminders_go_out_only_when_switched_on_only_to_people_who_have_not_confirmed_and_once_per_step()
    {
        var api = await StartedAsync();
        var clock = api.Services.GetRequiredService<FakeTimeProvider>();
        // reminders on the 25th, due on the 28th, then the 31st (the clock of the tests only goes forward, so the days are late in the month)
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 25, 9, 0, 0, TimeSpan.Zero));
        await SetSettingsAsync(api, enabled: false, reminderDay: 25, dueDay: 28);
        (await RemindersAsync(api)).ShouldBe(0); // off

        await SetSettingsAsync(api, enabled: true, reminderDay: 26, dueDay: 28);
        (await RemindersAsync(api)).ShouldBe(0); // switched on, but the reminder day (26th) has not come
        await ConfirmAsync(api, Erika); // has done it already
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Revisor)).ExitDate = new DateOnly(2026, 9, 30); // has left
            await db.SaveChangesAsync();
        }

        clock.SetUtcNow(new DateTimeOffset(2026, 10, 26, 6, 0, 0, TimeSpan.Zero));
        (await RemindersAsync(api)).ShouldBe(0); // not before 08:00
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 26, 9, 0, 0, TimeSpan.Zero));
        (await RemindersAsync(api)).ShouldBe(3); // Ben, Ingo and Hanna (the administration holds the right, too)
        (await RemindersAsync(api)).ShouldBe(0); // not twice
        var sent = await NotificationsAsync(api, "portal.itcheck-reminder.employee");
        sent.SelectMany(n => n.RecipientEmployeeIds).OrderBy(i => i).ToList().ShouldBe(new[] { Ben, It, Hanna }.OrderBy(i => i).ToList());
        sent.ShouldAllBe(n => n.Data.Count == 0);

        clock.SetUtcNow(new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero)); // the due day
        (await RemindersAsync(api)).ShouldBe(3);
        await ConfirmAsync(api, Ben);
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 31, 9, 0, 0, TimeSpan.Zero)); // three days later
        (await RemindersAsync(api)).ShouldBe(2); // Ben did it: only Ingo and Hanna
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 31, 15, 0, 0, TimeSpan.Zero));
        (await RemindersAsync(api)).ShouldBe(0);
    }

    [Fact]
    public async Task Old_confirmations_and_unused_screenshots_are_deleted_after_the_retention()
    {
        var api = await StartedAsync();
        await ConfirmAsync(api, Erika);
        var orphan = Guid.NewGuid();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.ItCheckImages.Add(new ItCheckImageRecord { Id = orphan, Extension = "png", UploadedBy = Ben, UploadedAt = Start.AddDays(-3) }); // uploaded and never used
            var oldImage = new ItCheckImageRecord { Extension = "png", UploadedBy = Ben, UploadedAt = Start.AddMonths(-14), UsedAt = Start.AddMonths(-14) };
            db.ItCheckImages.Add(oldImage);
            db.ItChecks.Add(new ItCheckRecord { EmployeeId = Ben, Month = new DateOnly(2025, 8, 1), Scan = Portal.Core.ItChecks.ItScanResult.Clean, Updates = Portal.Core.ItChecks.ItUpdateResult.UpToDate, SubmittedAt = Start.AddMonths(-14), ScanImageId = oldImage.Id, UpdatesImageId = oldImage.Id });
            await db.SaveChangesAsync();
        }

        using (var scope = api.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ItCheckService>().RunCleanupAsync(CancellationToken.None)).ShouldBeGreaterThan(0);
        }

        using var check = api.Services.CreateScope();
        var context = check.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await context.ItChecks.Select(c => c.Month).ToListAsync()).ShouldBe([new DateOnly(2026, 10, 1)]); // the one of August last year is gone, this month stays
        (await context.ItCheckImages.AnyAsync(i => i.Id == orphan)).ShouldBeFalse(); // never used, older than two days
        (await context.ItCheckImages.CountAsync()).ShouldBe(2); // the two of the current confirmation
    }

    [Fact]
    public async Task The_monthly_report_is_a_pdf_with_everybody_for_the_IT_only()
    {
        var api = await StartedAsync();
        await ConfirmAsync(api, Erika);
        await ConfirmAsync(api, Ben, scan: "threatfound", note: "Fund");

        using var response = await api.SendAsync(HttpMethod.Get, "/api/it-checks/report?month=2026-10", It);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        response.Content.Headers.ContentDisposition!.FileNameStar.ShouldBe("it-sicherheit-2026-10.pdf");
        var text = Encoding.ASCII.GetString(await response.Content.ReadAsByteArrayAsync());
        text.ShouldStartWith("%PDF-1.4");
        text.ShouldContain("Oktober 2026");
        text.ShouldContain("Erika Mustermann");
        text.ShouldContain("Ben Beispiel");
        text.ShouldContain("Ingo IT"); // did not confirm: in the list of the open ones
        text.ShouldContain("Teilnehmende: 5");

        foreach (var person in new Guid?[] { Erika, null })
        {
            using var other = await api.SendAsync(HttpMethod.Get, "/api/it-checks/report?month=2026-10", person);
            other.StatusCode.ShouldBe(person is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden);
        }

        using var future = await api.SendAsync(HttpMethod.Get, "/api/it-checks/report?month=2027-01", It);
        future.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        using var current = await api.SendAsync(HttpMethod.Get, "/api/it-checks/report", It);
        current.StatusCode.ShouldBe(HttpStatusCode.OK); // this month is the default
    }

    [Fact]
    public async Task Data_erasure_removes_confirmations_screenshots_and_reminder_marks_of_the_person()
    {
        var api = await StartedAsync();
        await ConfirmAsync(api, Erika);
        await ConfirmAsync(api, Ben);
        await SetSettingsAsync(api, enabled: true);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.ItCheckReminders.Add(new ItCheckReminderRecord { EmployeeId = Erika, Month = new DateOnly(2026, 10, 1), Key = 0, SentAt = Start });
            await db.SaveChangesAsync();
        }

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));

        using var check = api.Services.CreateScope();
        var context = check.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await context.ItChecks.Select(c => c.EmployeeId).ToListAsync()).ShouldBe([Ben]);
        (await context.ItCheckImages.Select(i => i.UploadedBy).Distinct().ToListAsync()).ShouldBe([Ben]);
        (await context.ItCheckReminders.CountAsync()).ShouldBe(0);
        Directory.GetFiles(api.ItCheckFolder).Length.ShouldBe(2); // only Ben's two files are left
    }
}
