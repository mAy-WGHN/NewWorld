using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Infrastructure;
using Portal.Infrastructure.Messaging;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The courier (decision 55): posts for the day, the week or the month, released with a confirmation, read by everybody. The clock is Friday 2026-10-23: the week
/// began on Monday the 19th, the month on 1 October. Hanna can do everything, Ben and Ingo write, Erika only reads, Rita has no rights.
/// </summary>
public sealed class NewsEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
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

    private static object Text(string text) => new { type = "doc", content = new[] { new { type = "paragraph", content = new[] { new { type = "text", text } } } } };

    private static object Post(string title, string scope = "day", string? date = null, bool important = false, string text = "Inhalt") => new { title, content = Text(text), scope, date, important };

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.NewsReadOwn));
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.NewsReadOwn), TestGrant.Everywhere(PortalPrivileges.NewsWrite));
        api.Grant(It, TestGrant.Everywhere(PortalPrivileges.NewsReadOwn), TestGrant.Everywhere(PortalPrivileges.NewsWrite));
        return api;
    }

    private static async Task<Guid> CreateAsync(PortalApi api, Guid author, object body) =>
        (await SendAsync(api, HttpMethod.Post, "/api/news", author, body, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    /// <summary>Releases a post; a second passes first so that "newest first" is clear.</summary>
    private static async Task PublishAsync(PortalApi api, Guid id, Guid by, bool notify = false)
    {
        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromSeconds(1));
        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/publish", by, new { confirmed = true, notify }, HttpStatusCode.OK);
    }

    private static async Task<List<JsonElement>> PostsAsync(PortalApi api, Guid reader, string scope, string? date = null)
    {
        var period = await SendAsync(api, HttpMethod.Get, $"/api/news?scope={scope}" + (date is null ? "" : $"&date={date}"), reader, expected: HttpStatusCode.OK);
        return [.. period.GetProperty("posts").EnumerateArray()];
    }

    private static async Task<List<SendNotification>> NewsNotificationsAsync(PortalApi api) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey.StartsWith("portal.news-", StringComparison.Ordinal))];

    // ------------------------------------------------------------------ writing and releasing

    [Fact]
    public async Task A_draft_is_seen_by_the_author_only_and_a_release_needs_the_confirmation()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api, Ben, Post("Outlook ist gestört", date: "2026-10-23"));

        (await PostsAsync(api, Erika, "day")).ShouldBeEmpty(); // a draft is nobody's news yet
        var mine = (await SendAsync(api, HttpMethod.Get, "/api/news/mine", Ben, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("status").GetString().ShouldBe("draft");
        mine.GetProperty("canEdit").GetBoolean().ShouldBeTrue();

        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/publish", Ben, new { }, HttpStatusCode.UnprocessableEntity); // no confirmation
        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/publish", Ben, new { confirmed = false }, HttpStatusCode.UnprocessableEntity);
        (await PostsAsync(api, Erika, "day")).ShouldBeEmpty();
        await PublishAsync(api, id, Ben);

        var shown = (await PostsAsync(api, Erika, "day")).Single();
        shown.GetProperty("title").GetString().ShouldBe("Outlook ist gestört");
        shown.GetProperty("authorName").GetString().ShouldBe("Ben Beispiel");
        shown.GetProperty("canEdit").GetBoolean().ShouldBeFalse(); // a reader changes nothing
        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/publish", Ben, new { confirmed = true }, HttpStatusCode.Conflict); // released already
    }

    [Fact]
    public async Task The_day_week_and_month_are_separate_and_important_posts_come_first_on_any_day_of_the_week_even_a_Sunday()
    {
        var api = await StartedAsync();
        var day = await CreateAsync(api, Ben, Post("Tag", "day", "2026-10-23"));
        var week = await CreateAsync(api, Ben, Post("Woche", "week", "2026-10-21")); // a Wednesday: the week of Monday the 19th
        var month = await CreateAsync(api, Ben, Post("Monat", "month", "2026-10-12"));
        var calm = await CreateAsync(api, Ben, Post("Ruhig", "day", "2026-10-23"));
        var urgent = await CreateAsync(api, Ben, Post("Dringend", "day", "2026-10-23", important: true));
        foreach (var id in new[] { day, week, month, calm, urgent })
        {
            await PublishAsync(api, id, Ben);
        }

        (await PostsAsync(api, Erika, "day")).Select(p => p.GetProperty("title").GetString()).ShouldBe(["Dringend", "Ruhig", "Tag"]); // important first, then the newest
        (await PostsAsync(api, Erika, "week")).Single().GetProperty("periodStart").GetString().ShouldBe("2026-10-19");
        (await PostsAsync(api, Erika, "week", "2026-10-25")).Single().GetProperty("title").GetString().ShouldBe("Woche"); // the Sunday still belongs to the week
        (await PostsAsync(api, Erika, "week", "2026-10-26")).ShouldBeEmpty();
        (await PostsAsync(api, Erika, "month", "2026-10-31")).Single().GetProperty("title").GetString().ShouldBe("Monat");
        (await PostsAsync(api, Erika, "month", "2026-09-30")).ShouldBeEmpty();

        // the posts of a Sunday and of a public holiday are plain days like every other
        api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(new DateTimeOffset(2026, 10, 25, 9, 0, 0, TimeSpan.Zero));
        var sunday = await CreateAsync(api, Ben, Post("Sonntag", "day", "2026-10-25"));
        await PublishAsync(api, sunday, Ben);
        (await PostsAsync(api, Erika, "day")).Single().GetProperty("title").GetString().ShouldBe("Sonntag");
    }

    [Fact]
    public async Task A_post_for_a_coming_period_is_shown_when_the_period_begins_and_one_for_a_past_period_is_refused()
    {
        var api = await StartedAsync();
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, Post("Gestern", "day", "2026-10-22"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, Post("Letzte Woche", "week", "2026-10-14"), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, Post("Diese Woche noch", "week", "2026-10-19"), HttpStatusCode.Created); // the week is still running

        var next = await CreateAsync(api, Ben, Post("Oktoberfest", "week", "2026-10-28")); // next week
        await PublishAsync(api, next, Ben);
        var early = await SendAsync(api, HttpMethod.Get, "/api/news?scope=week&date=2026-10-28", Erika, expected: HttpStatusCode.OK);
        early.GetProperty("begun").GetBoolean().ShouldBeFalse();
        early.GetProperty("posts").GetArrayLength().ShouldBe(0);
        (await PostsAsync(api, Erika, "week")).ShouldBeEmpty(); // not in this week's courier

        api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(new DateTimeOffset(2026, 10, 26, 7, 0, 0, TimeSpan.Zero)); // Monday
        (await PostsAsync(api, Erika, "week")).Single().GetProperty("title").GetString().ShouldBe("Oktoberfest");
    }

    [Fact]
    public async Task Title_text_and_scope_are_checked_and_the_text_is_cleaned()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, new { title = " ", content = Text("x"), scope = "day" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, new { title = "T", content = Text("x"), scope = "year" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, new { title = "T", content = new { type = "doc", content = Array.Empty<object>() }, scope = "day" }, HttpStatusCode.UnprocessableEntity); // empty
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, new { title = "T", content = new { type = "script" }, scope = "day" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, new { title = new string('x', 201), content = Text("x"), scope = "day" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/news", Ben, new { title = "T", content = Text("x"), scope = "day" }, HttpStatusCode.Created); // the day defaults to today
        await SendAsync(api, HttpMethod.Get, "/api/news?scope=quartal", Erika, expected: HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task An_author_changes_and_withdraws_and_deletes_their_own_posts_only_and_the_manager_all()
    {
        var api = await StartedAsync();
        var mine = await CreateAsync(api, Ben, Post("Von Ben"));
        await PublishAsync(api, mine, Ben);

        await SendAsync(api, HttpMethod.Put, $"/api/news/{mine}", It, Post("Geändert"), HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{mine}/withdraw", It, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Delete, $"/api/news/{mine}", It, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Put, $"/api/news/{Guid.NewGuid()}", Ben, Post("x"), HttpStatusCode.NotFound);
        (await SendAsync(api, HttpMethod.Get, "/api/news/mine", It, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0); // Ingo sees only his own

        var changed = await SendAsync(api, HttpMethod.Put, $"/api/news/{mine}", Ben, Post("Korrigiert", text: "Neuer Text"), HttpStatusCode.OK);
        changed.GetProperty("title").GetString().ShouldBe("Korrigiert");
        (await PostsAsync(api, Erika, "day")).Single().GetProperty("title").GetString().ShouldBe("Korrigiert"); // a correction is in the courier at once

        (await SendAsync(api, HttpMethod.Get, "/api/news/mine", Hanna, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(1); // the manager sees all
        await SendAsync(api, HttpMethod.Put, $"/api/news/{mine}", Hanna, Post("Vom Chef"), HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{mine}/withdraw", Ben, null, HttpStatusCode.OK);
        (await PostsAsync(api, Erika, "day")).ShouldBeEmpty();
        await SendAsync(api, HttpMethod.Post, $"/api/news/{mine}/withdraw", Ben, null, HttpStatusCode.Conflict); // is a draft already
        await SendAsync(api, HttpMethod.Delete, $"/api/news/{mine}", Hanna, null, HttpStatusCode.NoContent);
        (await SendAsync(api, HttpMethod.Get, "/api/news/mine", Ben, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Everybody_is_asked_for_nothing_but_rights_are_needed_for_each_action()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api, Ben, Post("x"));

        await SendAsync(api, HttpMethod.Get, "/api/news?scope=day", null, null, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Get, "/api/news?scope=day", Revisor, null, HttpStatusCode.Forbidden); // no right to read
        await SendAsync(api, HttpMethod.Get, "/api/news/unread", Revisor, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/news/read", Revisor, new { ids = new[] { id } }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/news", Erika, Post("x"), HttpStatusCode.Forbidden); // read only
        await SendAsync(api, HttpMethod.Get, "/api/news/mine", Erika, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Put, $"/api/news/{id}", Erika, Post("x"), HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/publish", Erika, new { confirmed = true }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Delete, $"/api/news/{id}", Erika, null, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/news", null, Post("x"), HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------ reading

    [Fact]
    public async Task Unread_posts_are_counted_for_the_running_periods_and_reading_clears_them_for_that_person_only()
    {
        var api = await StartedAsync();
        var day = await CreateAsync(api, Ben, Post("Tag", "day", "2026-10-23"));
        var week = await CreateAsync(api, Ben, Post("Woche", "week", "2026-10-23"));
        var old = await CreateAsync(api, Ben, Post("Vorwoche", "week", "2026-10-19"));
        var month = await CreateAsync(api, Ben, Post("Monat", "month", "2026-10-23"));
        var draft = await CreateAsync(api, Ben, Post("Entwurf", "day", "2026-10-23"));
        foreach (var id in new[] { day, week, old, month })
        {
            await PublishAsync(api, id, Ben);
        }

        var before = await SendAsync(api, HttpMethod.Get, "/api/news/unread", Erika, expected: HttpStatusCode.OK);
        before.GetProperty("day").GetInt32().ShouldBe(1);
        before.GetProperty("week").GetInt32().ShouldBe(2); // "Woche" and the one of Monday 19th are the same week
        before.GetProperty("month").GetInt32().ShouldBe(1);
        before.GetProperty("total").GetInt32().ShouldBe(4); // the draft does not count

        (await PostsAsync(api, Erika, "day")).Single().GetProperty("read").GetBoolean().ShouldBeFalse();
        await SendAsync(api, HttpMethod.Post, "/api/news/read", Erika, new { ids = new[] { day, week, draft, Guid.NewGuid() } }, HttpStatusCode.NoContent); // a draft and an unknown id are ignored
        await SendAsync(api, HttpMethod.Post, "/api/news/read", Erika, new { ids = new[] { day } }, HttpStatusCode.NoContent); // twice is fine

        (await SendAsync(api, HttpMethod.Get, "/api/news/unread", Erika, expected: HttpStatusCode.OK)).GetProperty("total").GetInt32().ShouldBe(2);
        (await PostsAsync(api, Erika, "day")).Single().GetProperty("read").GetBoolean().ShouldBeTrue();
        (await SendAsync(api, HttpMethod.Get, "/api/news/unread", Ben, expected: HttpStatusCode.OK)).GetProperty("total").GetInt32().ShouldBe(4); // Ben has not read them
        (await PostsAsync(api, Ben, "day")).Single().GetProperty("read").GetBoolean().ShouldBeFalse();

        await SendAsync(api, HttpMethod.Post, $"/api/news/{day}/withdraw", Ben, null, HttpStatusCode.OK);
        await PublishAsync(api, day, Ben);
        (await PostsAsync(api, Erika, "day")).Single().GetProperty("read").GetBoolean().ShouldBeFalse(); // released again: new for everybody
    }

    [Fact]
    public async Task Data_erasure_removes_what_a_person_has_read_but_not_the_posts()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api, Ben, Post("x"));
        await PublishAsync(api, id, Ben);
        await SendAsync(api, HttpMethod.Post, "/api/news/read", Erika, new { ids = new[] { id } }, HttpStatusCode.NoContent);

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.NewsReads.CountAsync()).ShouldBe(0);
        (await db.NewsPosts.CountAsync()).ShouldBe(1);
    }

    // ------------------------------------------------------------------ confirmation ("Verstanden") of important posts

    [Fact]
    public async Task Seeing_an_important_post_is_not_a_confirmation_and_only_Verstanden_takes_the_signal_away()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api, Ben, Post("Wichtig", important: true));
        await PublishAsync(api, id, Ben);

        await SendAsync(api, HttpMethod.Post, "/api/news/read", Erika, new { ids = new[] { id } }, HttpStatusCode.NoContent); // seen in the courier
        (await PostsAsync(api, Erika, "day")).Single().GetProperty("read").GetBoolean().ShouldBeFalse(); // the signal stays

        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/acknowledge", Erika, null, HttpStatusCode.NoContent);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/acknowledge", Erika, null, HttpStatusCode.NoContent); // twice is fine
        (await PostsAsync(api, Erika, "day")).Single().GetProperty("read").GetBoolean().ShouldBeTrue();
        (await PostsAsync(api, It, "day")).Single().GetProperty("read").GetBoolean().ShouldBeFalse(); // others are not affected
    }

    [Fact]
    public async Task Only_a_released_important_post_that_applies_can_be_confirmed()
    {
        var api = await StartedAsync();
        var ordinary = await CreateAsync(api, Ben, Post("Gewöhnlich"));
        var draft = await CreateAsync(api, Ben, Post("Entwurf", important: true));
        var future = await CreateAsync(api, Ben, Post("Später", "day", "2026-10-30", important: true));
        await PublishAsync(api, ordinary, Ben);
        await PublishAsync(api, future, Ben);

        await SendAsync(api, HttpMethod.Post, $"/api/news/{ordinary}/acknowledge", Erika, null, HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{draft}/acknowledge", Erika, null, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{future}/acknowledge", Erika, null, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{Guid.NewGuid()}/acknowledge", Erika, null, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{ordinary}/acknowledge", Revisor, null, HttpStatusCode.Forbidden); // no right to read the courier
    }

    [Fact]
    public async Task The_statistic_shows_who_confirmed_and_who_has_not_and_who_only_saw_it()
    {
        var api = await StartedAsync();
        api.Grant(Hanna, TestGrant.Everywhere(PortalPrivileges.NewsReadStatistics));
        var id = await CreateAsync(api, Ben, Post("Wichtig", important: true));
        await PublishAsync(api, id, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{id}/acknowledge", Erika, null, HttpStatusCode.NoContent);
        await SendAsync(api, HttpMethod.Post, "/api/news/read", It, new { ids = new[] { id } }, HttpStatusCode.NoContent);

        var report = await SendAsync(api, HttpMethod.Get, $"/api/news/{id}/acknowledgements", Hanna, expected: HttpStatusCode.OK);

        var people = report.GetProperty("people").EnumerateArray().ToList();
        report.GetProperty("total").GetInt32().ShouldBe(people.Count);
        people.Select(p => p.GetProperty("employeeId").GetGuid()).ShouldNotContain(Ben); // the author does not confirm their own post
        report.GetProperty("acknowledged").GetInt32().ShouldBe(1);
        people.Single(p => p.GetProperty("employeeId").GetGuid() == Erika).GetProperty("acknowledgedAt").ValueKind.ShouldBe(JsonValueKind.String);
        var ingo = people.Single(p => p.GetProperty("employeeId").GetGuid() == It);
        ingo.GetProperty("acknowledgedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        ingo.GetProperty("readAt").ValueKind.ShouldBe(JsonValueKind.String); // seen, not confirmed
        people[^1].GetProperty("employeeId").GetGuid().ShouldBe(Erika); // the open ones come first, the confirmed last
    }

    [Fact]
    public async Task The_statistic_lists_the_released_important_posts_with_the_numbers_and_needs_its_own_right()
    {
        var api = await StartedAsync();
        api.Grant(Hanna, TestGrant.Everywhere(PortalPrivileges.NewsReadStatistics));
        var important = await CreateAsync(api, Ben, Post("Wichtig", important: true));
        var draft = await CreateAsync(api, Ben, Post("Entwurf", important: true));
        var ordinary = await CreateAsync(api, Ben, Post("Gewöhnlich"));
        await PublishAsync(api, important, Ben);
        await PublishAsync(api, ordinary, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/news/{important}/acknowledge", Erika, null, HttpStatusCode.NoContent);

        var list = (await SendAsync(api, HttpMethod.Get, "/api/news/statistics", Hanna, expected: HttpStatusCode.OK)).EnumerateArray().ToList();

        var item = list.ShouldHaveSingleItem(); // no draft, no ordinary post
        item.GetProperty("id").GetGuid().ShouldBe(important);
        item.GetProperty("acknowledged").GetInt32().ShouldBe(1);
        item.GetProperty("total").GetInt32().ShouldBeGreaterThan(1);
        item.GetProperty("authorName").GetString().ShouldNotBeNullOrEmpty();
        draft.ShouldNotBe(Guid.Empty);

        // the right to write or to read does not show the statistic
        await SendAsync(api, HttpMethod.Get, "/api/news/statistics", Ben, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/news/statistics", Erika, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, $"/api/news/{important}/acknowledgements", Ben, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, $"/api/news/{important}/acknowledgements", Erika, expected: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_detail_of_the_statistic_is_only_for_released_important_posts()
    {
        var api = await StartedAsync();
        api.Grant(Hanna, TestGrant.Everywhere(PortalPrivileges.NewsReadStatistics));
        var important = await CreateAsync(api, Ben, Post("Wichtig", important: true));
        var ordinary = await CreateAsync(api, Ben, Post("Gewöhnlich"));
        await PublishAsync(api, ordinary, Ben);

        await SendAsync(api, HttpMethod.Get, $"/api/news/{important}/acknowledgements", Hanna, expected: HttpStatusCode.Conflict); // still a draft
        await SendAsync(api, HttpMethod.Get, $"/api/news/{ordinary}/acknowledgements", Hanna, expected: HttpStatusCode.Conflict); // not important
        await SendAsync(api, HttpMethod.Get, $"/api/news/{Guid.NewGuid()}/acknowledgements", Hanna, expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task People_who_have_left_or_not_yet_started_are_not_expected_to_confirm()
    {
        var api = await StartedAsync();
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.NewsReadOwn), TestGrant.Everywhere(PortalPrivileges.NewsWrite), TestGrant.Everywhere(PortalPrivileges.NewsReadStatistics));
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Revisor)).ExitDate = new DateOnly(2026, 10, 1);
            (await db.People.SingleAsync(p => p.EmployeeId == Hanna)).EntryDate = new DateOnly(2026, 11, 1);
            await db.SaveChangesAsync();
        }

        var id = await CreateAsync(api, Ben, Post("Wichtig", important: true));
        await PublishAsync(api, id, Ben);

        var ids = (await SendAsync(api, HttpMethod.Get, $"/api/news/{id}/acknowledgements", Ben, expected: HttpStatusCode.OK)).GetProperty("people").EnumerateArray()
            .Select(p => p.GetProperty("employeeId").GetGuid()).ToList();
        ids.ShouldNotContain(Revisor);
        ids.ShouldNotContain(Hanna);
        ids.ShouldContain(Erika);
    }

    // ------------------------------------------------------------------ notifying

    [Fact]
    public async Task Releasing_can_tell_everybody_who_has_not_left_without_content_and_not_the_author()
    {
        var api = await StartedAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Revisor)).ExitDate = new DateOnly(2026, 10, 1); // has left
            await db.SaveChangesAsync();
        }

        var quiet = await CreateAsync(api, Ben, Post("Leise"));
        await PublishAsync(api, quiet, Ben); // no notification asked for
        (await NewsNotificationsAsync(api)).ShouldBeEmpty();

        var loud = await CreateAsync(api, Ben, Post("Laut", text: "Geheimer Inhalt"));
        await PublishAsync(api, loud, Ben, notify: true);

        var sent = (await NewsNotificationsAsync(api)).Single();
        sent.TemplateKey.ShouldBe("portal.news-published.employee");
        sent.RecipientEmployeeIds.OrderBy(i => i).ToList().ShouldBe(new[] { Hanna, Erika, It }.OrderBy(i => i).ToList()); // not Ben (the author), not Rita (has left)
        sent.Data.ShouldBeEmpty(); // no content
        sent.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push], ignoreOrder: true);
        sent.DeepLink.ShouldBe("/news");
    }

    [Fact]
    public async Task An_important_post_uses_the_important_template_and_a_big_company_is_told_in_blocks()
    {
        var api = await StartedAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            for (var i = 0; i < 2100; i++)
            {
                db.People.Add(new PersonRecord { EmployeeId = Guid.NewGuid(), Name = $"Person {i}" });
            }

            await db.SaveChangesAsync();
        }

        var id = await CreateAsync(api, Ben, Post("Outlook ist gestört", important: true));
        await PublishAsync(api, id, Ben, notify: true);

        var sent = await NewsNotificationsAsync(api);
        sent.ShouldAllBe(n => n.TemplateKey == "portal.news-important.employee");
        sent.Count.ShouldBe(3); // 2104 people in blocks of at most 1000
        sent.ShouldAllBe(n => n.RecipientEmployeeIds.Count <= 1000);
        sent.SelectMany(n => n.RecipientEmployeeIds).Distinct().Count().ShouldBe(2104);
        sent.Select(n => n.NotificationId).Distinct().Count().ShouldBe(3); // each block has its own id
    }

    [Fact]
    public async Task Notifying_is_only_possible_for_a_post_that_already_applies()
    {
        var api = await StartedAsync();
        var next = await CreateAsync(api, Ben, Post("Nächste Woche", "week", "2026-10-28"));

        await SendAsync(api, HttpMethod.Post, $"/api/news/{next}/publish", Ben, new { confirmed = true, notify = true }, HttpStatusCode.UnprocessableEntity);
        await PublishAsync(api, next, Ben, notify: false); // released quietly for next week
        (await NewsNotificationsAsync(api)).ShouldBeEmpty();
    }
}
