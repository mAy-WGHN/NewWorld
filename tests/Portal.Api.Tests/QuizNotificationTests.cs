using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Quiz;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;
using static Portal.Api.Tests.QuizAssignmentEndpointTests;
using static Portal.Api.Tests.QuizRunEndpointTests;

namespace Portal.Api.Tests;

/// <summary>
/// The notifications and reminders of the quiz (decision 51, step 6). Push and mail never carry anything; only InApp may name a person and a segment. The fixed
/// clock is Friday 2026-10-23, 12:00 UTC = 14:00 local (CEST); an assignment made then is due 2026-11-06.
/// </summary>
public sealed class QuizNotificationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid District = Guid.Parse("00000000-0000-0000-0000-0000000d1700");

    /// <summary>Erika takes the quiz (store A). Revisor manages store A (status), Ben leads the district with store A, It is the team of the sales segment.</summary>
    private async Task<PortalApi> StartUpAsync()
    {
        var api = await StartAsync(postgres);
        var structure = new
        {
            districts = new object[] { new { id = District, name = "Süd", leaderIds = new[] { Ben } } },
            regions = Array.Empty<object>(),
            stores = new object[] { new { storeId = StoreA, districtId = District, regionId = (Guid?)null } },
        };
        (await api.SendAsync(HttpMethod.Put, "/api/logbook/structure", Hanna, structure)).Dispose();
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        api.Grant(Revisor, new TestGrant(PortalPrivileges.QuizReadStatus, StoreIds: [StoreA]));
        return api;
    }

    private static async Task<List<SendNotification>> SentAsync(PortalApi api) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey.StartsWith("portal.quiz-", StringComparison.Ordinal))];

    private static FakeTimeProvider Clock(PortalApi api) => api.Services.GetRequiredService<FakeTimeProvider>();

    private static QuizAssignmentBackgroundService Background(PortalApi api) =>
        api.Services.GetServices<IHostedService>().OfType<QuizAssignmentBackgroundService>().Single();

    private static async Task RunAtAsync(PortalApi api, DateTimeOffset utc)
    {
        Clock(api).SetUtcNow(utc);
        await Background(api).RunOnceAsync(CancellationToken.None);
    }

    private static async Task<List<SendNotification>> OfAsync(PortalApi api, string template) => [.. (await SentAsync(api)).Where(n => n.TemplateKey == template)];

    // ------------------------------------------------------------------ events

    [Fact]
    public async Task A_manual_assignment_tells_the_person_with_a_generic_push_and_no_data()
    {
        await using var api = await StartUpAsync();

        (await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = new[] { Erika } })).Dispose();

        var sent = (await OfAsync(api, QuizNotifier.Assigned)).Single();
        sent.RecipientEmployeeIds.ShouldBe([Erika]);
        sent.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push]);
        sent.Data.ShouldBeEmpty();
        sent.DeepLink.ShouldBe("/quiz");
    }

    [Fact]
    public async Task A_failed_run_tells_the_person_the_assigner_and_the_team_with_name_and_segment_in_the_portal_only()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        api.Grant(It, TestGrant.Everywhere(QuizSegmentRules.ManagePrivilege("sales")));
        (await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = new[] { Erika } })).Dispose();
        using var mine = await api.SendAsync(HttpMethod.Get, "/api/quiz/me", Erika);
        var assignment = (await DataAsync(mine)).GetProperty("items")[0].GetProperty("id").GetGuid();

        await RunAsync(api, assignment, ("sales", false));

        var result = (await OfAsync(api, QuizNotifier.ResultToPerson)).Single();
        result.RecipientEmployeeIds.ShouldBe([Erika]);
        result.Channels.ShouldBe([NotificationChannel.InApp]);
        (await OfAsync(api, QuizNotifier.ResultToAssigner)).Single().RecipientEmployeeIds.ShouldBe([Hanna]);
        var team = (await OfAsync(api, QuizNotifier.FailedSegment)).Single();
        team.RecipientEmployeeIds.ShouldContain(It);
        team.Channels.ShouldBe([NotificationChannel.InApp]); // the name never goes to push
        team.Data["DP.person"].ShouldBe("Erika Mustermann");
        team.Data["DP.segment"].ShouldBe("SALES");
    }

    [Fact]
    public async Task A_passed_run_does_not_tell_the_team_and_a_non_manual_run_not_the_assigner()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        var assignment = await AssignAsync(api, Erika);

        await RunAsync(api, assignment, ("sales", true));

        (await OfAsync(api, QuizNotifier.FailedSegment)).ShouldBeEmpty();
        (await OfAsync(api, QuizNotifier.ResultToAssigner)).ShouldBeEmpty();
        (await OfAsync(api, QuizNotifier.ResultToPerson)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_appeal_tells_the_team_and_its_decision_the_person()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        api.Grant(It, TestGrant.Everywhere(QuizSegmentRules.ManagePrivilege("sales")));
        var assignment = await AssignAsync(api, Erika);
        var failed = await RunAsync(api, assignment, ("sales", false));
        var question = failed.GetProperty("questions")[0].GetProperty("id").GetGuid();

        using var appeal = await api.SendAsync(HttpMethod.Post, $"/api/quiz/runs/{failed.GetProperty("runId").GetGuid()}/questions/{question}/appeal", Erika, new { reason = "Unklar." });
        appeal.StatusCode.ShouldBe(HttpStatusCode.Created);

        var received = (await OfAsync(api, QuizNotifier.AppealReceived)).Single();
        received.RecipientEmployeeIds.ShouldContain(It);
        received.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push]);
        received.Data.ShouldBeEmpty();

        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/appeals", It);
        var appealId = (await DataAsync(list)).EnumerateArray().Single().GetProperty("id").GetGuid();
        (await api.SendAsync(HttpMethod.Post, $"/api/quiz/segments/sales/appeals/{appealId}/decide", It, new { accept = false, reason = "Eindeutig." })).Dispose();

        (await OfAsync(api, QuizNotifier.AppealDecided)).Single().RecipientEmployeeIds.ShouldBe([Erika]);
    }

    [Fact]
    public async Task Showing_failed_segments_tells_the_store_managers_in_the_portal()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await RunAsync(api, assignment, ("sales", false));
        api.Grant(Ben, TestGrant.Everywhere(QuizSegmentRules.ManagePrivilege("sales")), TestGrant.Everywhere(PortalPrivileges.QuizShareFailures));

        (await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Ben, new { })).Dispose();

        var sent = (await OfAsync(api, QuizNotifier.FailuresShared)).Single();
        sent.RecipientEmployeeIds.ShouldBe([Revisor]);
        sent.Channels.ShouldBe([NotificationChannel.InApp]);
    }

    // ------------------------------------------------------------------ reminders

    [Fact]
    public async Task Reminders_come_a_week_before_on_the_day_and_then_every_three_days_five_at_most()
    {
        await using var api = await StartUpAsync();
        await AssignAsync(api, Erika);
        var due = new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.Zero); // 11:00 local

        await RunAtAsync(api, new(2026, 10, 29, 10, 0, 0, TimeSpan.Zero));
        (await OfAsync(api, QuizNotifier.Reminder)).ShouldBeEmpty(); // 8 days before

        await RunAtAsync(api, new(2026, 10, 30, 10, 0, 0, TimeSpan.Zero));
        (await OfAsync(api, QuizNotifier.Reminder)).Count.ShouldBe(1); // 7 days before
        await RunAtAsync(api, new(2026, 10, 30, 14, 0, 0, TimeSpan.Zero));
        (await OfAsync(api, QuizNotifier.Reminder)).Count.ShouldBe(1); // not twice on a day

        foreach (var offset in new[] { 0, 3, 6, 9, 12, 20 })
        {
            await RunAtAsync(api, due.AddDays(offset));
        }

        var reminders = await OfAsync(api, QuizNotifier.Reminder);
        reminders.Count.ShouldBe(5); // 7 before, the day, +3, +6, +9: no more
        reminders.ShouldAllBe(r => r.RecipientEmployeeIds.SequenceEqual(new[] { Erika }) && r.Data.Count == 0 && r.Channels.Count == 2);
    }

    [Fact]
    public async Task A_missed_reminder_is_skipped_and_only_the_latest_goes_out_and_nothing_before_eight()
    {
        await using var api = await StartUpAsync();
        await AssignAsync(api, Erika);

        await RunAtAsync(api, new(2026, 11, 10, 5, 0, 0, TimeSpan.Zero)); // 06:00 local
        (await OfAsync(api, QuizNotifier.Reminder)).ShouldBeEmpty();

        await RunAtAsync(api, new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero)); // four days after the due date: the +3 one
        (await OfAsync(api, QuizNotifier.Reminder)).Count.ShouldBe(1);
        await RunAtAsync(api, new(2026, 11, 11, 10, 0, 0, TimeSpan.Zero));
        (await OfAsync(api, QuizNotifier.Reminder)).Count.ShouldBe(1); // the earlier ones are not made up
    }

    [Fact]
    public async Task Nobody_is_reminded_after_finishing_or_leaving()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        var done = await AssignAsync(api, Erika);
        await RunAsync(api, done, ("sales", true));
        var left = await AssignAsync(api, Ben);
        using (var scoped = api.Services.CreateScope())
        {
            var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Ben)).ExitDate = new DateOnly(2026, 10, 25);
            await db.SaveChangesAsync();
        }

        await RunAtAsync(api, new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero));

        (await OfAsync(api, QuizNotifier.Reminder)).ShouldBeEmpty();
        left.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Once_overdue_by_the_set_days_the_store_manager_is_told_with_push_and_the_district_quietly_once()
    {
        await using var api = await StartUpAsync();
        await AssignAsync(api, Erika);

        await RunAtAsync(api, new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero)); // 13 days after the due date
        (await OfAsync(api, QuizNotifier.OverdueStore)).ShouldBeEmpty();

        await RunAtAsync(api, new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero)); // 14 days
        await RunAtAsync(api, new(2026, 11, 21, 10, 0, 0, TimeSpan.Zero));

        var store = (await OfAsync(api, QuizNotifier.OverdueStore)).Single();
        store.RecipientEmployeeIds.ShouldBe([Revisor]);
        store.Channels.ShouldBe([NotificationChannel.InApp, NotificationChannel.Push]);
        var district = (await OfAsync(api, QuizNotifier.OverdueDistrict)).Single();
        district.RecipientEmployeeIds.ShouldBe([Ben]);
        district.Channels.ShouldBe([NotificationChannel.InApp]); // quiet
        store.Data.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_person_who_has_not_finished_after_the_deadline_is_reported_to_all_teams_once()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        api.Grant(It, TestGrant.Everywhere(QuizSegmentRules.ManagePrivilege("sales")));
        await AssignAsync(api, Erika); // reason Initial

        await RunAtAsync(api, new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero)); // the due day itself: not yet
        (await OfAsync(api, QuizNotifier.NewHireOpen)).ShouldBeEmpty();

        await RunAtAsync(api, new(2026, 11, 7, 10, 0, 0, TimeSpan.Zero));
        await RunAtAsync(api, new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero));

        var sent = (await OfAsync(api, QuizNotifier.NewHireOpen)).Single();
        sent.RecipientEmployeeIds.ShouldContain(It);
        sent.Channels.ShouldBe([NotificationChannel.InApp]);
        sent.Data.ShouldBeEmpty();
    }
}
