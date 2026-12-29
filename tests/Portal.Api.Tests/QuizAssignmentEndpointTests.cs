using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Portal.Core;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Quiz;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;
using static Portal.Api.Tests.QuizRunEndpointTests;

namespace Portal.Api.Tests;

/// <summary>
/// Assignments of the quiz (decision 51, step 3): settings of the administration, manual and automatic assignment, "my quiz", and what a submitted run
/// means for the obligation (passed, repeat one segment, repeat everything, each with a deadline).
/// </summary>
public sealed class QuizAssignmentEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static async Task<PortalApi> StartUpAsync(PostgresFixture postgres)
    {
        var api = await StartAsync(postgres);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        return api;
    }

    private static async Task<JsonElement> MineAsync(PortalApi api, Guid person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/quiz/me", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    // ------------------------------------------------------------------ settings

    [Fact]
    public async Task The_settings_start_with_everything_automatic_switched_off_and_the_administration_changes_them()
    {
        await using var api = await StartAsync(postgres);

        using var first = await api.SendAsync(HttpMethod.Get, "/api/quiz/settings", Hanna);
        var defaults = await DataAsync(first);
        defaults.GetProperty("assignFrom").ValueKind.ShouldBe(JsonValueKind.Null);
        defaults.GetProperty("refreshMonths").GetInt32().ShouldBe(0);
        defaults.GetProperty("newHireDays").GetInt32().ShouldBe(14);
        defaults.GetProperty("retryDays").GetInt32().ShouldBe(14);

        using var save = await api.SendAsync(HttpMethod.Put, "/api/quiz/settings", Hanna, new { assignFrom = "2026-11-01", refreshMonths = 12, newHireDays = 21, retryDays = 10, appealDays = 7, overdueDays = 14 });
        save.StatusCode.ShouldBe(HttpStatusCode.OK, await save.Content.ReadAsStringAsync());
        using var again = await api.SendAsync(HttpMethod.Get, "/api/quiz/settings", Hanna);
        var saved = await DataAsync(again);
        saved.GetProperty("assignFrom").GetString().ShouldBe("2026-11-01");
        saved.GetProperty("refreshMonths").GetInt32().ShouldBe(12);
        saved.GetProperty("retryDays").GetInt32().ShouldBe(10);
    }

    [Fact]
    public async Task Settings_need_sensible_values_and_the_right()
    {
        await using var api = await StartAsync(postgres);

        using var tooLong = await api.SendAsync(HttpMethod.Put, "/api/quiz/settings", Hanna, new { refreshMonths = 500, newHireDays = 14, retryDays = 14, appealDays = 14, overdueDays = 14 });
        using var zero = await api.SendAsync(HttpMethod.Put, "/api/quiz/settings", Hanna, new { refreshMonths = 12, newHireDays = 0, retryDays = 14, appealDays = 14, overdueDays = 14 });
        using var noRight = await api.SendAsync(HttpMethod.Put, "/api/quiz/settings", Erika, new { refreshMonths = 12, newHireDays = 14, retryDays = 14, appealDays = 14, overdueDays = 14 });
        using var noRead = await api.SendAsync(HttpMethod.Get, "/api/quiz/settings", Erika);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/quiz/settings", null);

        tooLong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        zero.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        noRead.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------ manual

    [Fact]
    public async Task A_manual_assignment_is_the_whole_quiz_and_a_person_with_an_open_one_is_skipped()
    {
        await using var api = await StartUpAsync(postgres);

        using var first = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = new[] { Erika, Ben } });
        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        var created = (await DataAsync(first)).GetProperty("created");
        created.GetArrayLength().ShouldBe(2);
        created[0].GetProperty("dueOn").GetString().ShouldBe("2026-11-06"); // 23 October 2026 + 14 days

        using var again = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = new[] { Erika, Revisor } });
        var data = await DataAsync(again);
        data.GetProperty("created").GetArrayLength().ShouldBe(1);
        data.GetProperty("skipped").EnumerateArray().Select(e => e.GetGuid()).ShouldBe([Erika]);

        var mine = await MineAsync(api, Erika);
        var item = mine.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("reason").GetString().ShouldBe("manual");
        item.GetProperty("state").GetString().ShouldBe("open");
        item.GetProperty("overdue").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_manual_assignment_follows_the_reach_of_the_right_and_needs_known_people()
    {
        await using var api = await StartUpAsync(postgres);
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.QuizTake), new TestGrant(PortalPrivileges.QuizAssign, StoreIds: [StoreA]));

        using var inReach = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Revisor, new { employeeIds = new[] { Erika } }); // home store A
        using var outOfReach = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Revisor, new { employeeIds = new[] { Ben } }); // home store B
        using var unknown = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = new[] { Guid.NewGuid() } });
        using var empty = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = Array.Empty<Guid>() });
        using var noRight = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Erika, new { employeeIds = new[] { Ben } });
        using var anonymous = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", null, new { employeeIds = new[] { Ben } });

        inReach.StatusCode.ShouldBe(HttpStatusCode.Created);
        outOfReach.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        empty.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_whole_store_is_assigned_by_the_main_store_without_people_who_have_left_or_have_it_open()
    {
        await using var api = await StartUpAsync(postgres);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == It)).ExitDate = new DateOnly(2026, 10, 1); // has left
            await db.SaveChangesAsync();
        }

        (await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { employeeIds = new[] { Erika } })).Dispose();
        using var response = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { storeIds = new[] { StoreA } });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var data = await DataAsync(response);
        data.GetProperty("created").EnumerateArray().Select(e => e.GetProperty("employeeId").GetGuid()).ShouldBe([Hanna, Revisor], ignoreOrder: true);
        data.GetProperty("skipped").EnumerateArray().Select(e => e.GetGuid()).ShouldBe([Erika]);
    }

    [Fact]
    public async Task A_store_assignment_follows_the_reach_of_the_right_and_needs_a_known_store()
    {
        await using var api = await StartUpAsync(postgres);
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.QuizTake), new TestGrant(PortalPrivileges.QuizAssign, StoreIds: [StoreA]));

        using var stores = await api.SendAsync(HttpMethod.Get, "/api/quiz/stores", Revisor);
        using var inReach = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Revisor, new { storeIds = new[] { StoreA } });
        using var outOfReach = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Revisor, new { storeIds = new[] { StoreB } });
        using var emptyForeign = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Revisor, new { storeIds = new[] { StoreC } });
        using var unknown = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { storeIds = new[] { Guid.NewGuid() } });
        using var nobody = await api.SendAsync(HttpMethod.Post, "/api/quiz/assignments", Hanna, new { storeIds = new[] { StoreC } });
        using var noRight = await api.SendAsync(HttpMethod.Get, "/api/quiz/stores", Erika);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/quiz/stores", null);

        var listed = (await DataAsync(stores)).EnumerateArray().Single();
        listed.GetProperty("storeId").GetGuid().ShouldBe(StoreA);
        listed.GetProperty("people").GetInt32().ShouldBe(4);
        inReach.StatusCode.ShouldBe(HttpStatusCode.Created);
        outOfReach.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        emptyForeign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        nobody.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_assignment_is_overdue_after_its_due_date_and_my_quiz_is_only_mine()
    {
        await using var api = await StartUpAsync(postgres);
        await AssignAsync(api, Erika);
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        var clock = api.Services.GetRequiredService<FakeTimeProvider>();

        (await MineAsync(api, Erika)).GetProperty("items")[0].GetProperty("overdue").GetBoolean().ShouldBeFalse();
        clock.Advance(TimeSpan.FromDays(15));

        (await MineAsync(api, Erika)).GetProperty("items")[0].GetProperty("overdue").GetBoolean().ShouldBeTrue();
        (await MineAsync(api, Ben)).GetProperty("items").GetArrayLength().ShouldBe(0);
        using var noRight = await api.SendAsync(HttpMethod.Get, "/api/quiz/me", Revisor);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ automatic

    private static async Task<List<QuizAssignmentRecord>> RunAutomaticAsync(PortalApi api)
    {
        using var scoped = api.Services.CreateScope();
        return [.. await scoped.ServiceProvider.GetRequiredService<QuizAssignmentService>().RunAutomaticAsync(CancellationToken.None)];
    }

    private static async Task SetUpAutomaticAsync(PortalApi api, int refreshMonths, DateOnly? assignFrom, DateOnly? erikaEntry = null, QuizAssignmentRecord? benPassed = null)
    {
        using var scoped = api.Services.CreateScope();
        var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
        db.QuizSettings.Add(new QuizSettingsRecord { AssignFrom = assignFrom, RefreshMonths = refreshMonths });
        (await db.People.SingleAsync(p => p.EmployeeId == Erika)).EntryDate = erikaEntry;
        if (benPassed is not null)
        {
            db.QuizAssignments.Add(benPassed);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_new_person_gets_the_quiz_once_from_the_entry_date()
    {
        await using var api = await StartUpAsync(postgres);
        await SetUpAutomaticAsync(api, 0, new DateOnly(2026, 10, 1), erikaEntry: new DateOnly(2026, 10, 20));

        var first = await RunAutomaticAsync(api);
        var again = await RunAutomaticAsync(api);

        first.Select(a => a.EmployeeId).ShouldBe([Erika]);
        first[0].Reason.ShouldBe(QuizAssignmentReason.Initial);
        first[0].DueOn.ShouldBe(new DateOnly(2026, 11, 6));
        again.ShouldBeEmpty();
    }

    [Fact]
    public async Task Nothing_happens_automatically_while_the_administration_has_not_switched_it_on()
    {
        await using var api = await StartUpAsync(postgres);
        await SetUpAutomaticAsync(api, 0, assignFrom: null, erikaEntry: new DateOnly(2026, 10, 20));

        (await RunAutomaticAsync(api)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_refresh_follows_the_last_passed_quiz_after_the_set_interval()
    {
        await using var api = await StartUpAsync(postgres);
        var passed = new QuizAssignmentRecord
        {
            EmployeeId = Ben,
            Reason = QuizAssignmentReason.Initial,
            CreatedAt = Start.AddMonths(-14),
            DueOn = new DateOnly(2025, 9, 1),
            State = QuizAssignmentState.Passed,
            CompletedAt = Start.AddMonths(-13),
        };
        await SetUpAutomaticAsync(api, 12, assignFrom: null, benPassed: passed);

        var created = await RunAutomaticAsync(api);

        created.Single().EmployeeId.ShouldBe(Ben);
        created.Single().Reason.ShouldBe(QuizAssignmentReason.Refresh);
    }

    // ------------------------------------------------------------------ result and repetition

    internal static async Task<JsonElement> RunAsync(PortalApi api, Guid assignment, params (string Segment, bool Right)[] answers)
    {
        var run = await StartRunAsync(api, assignment);
        var runId = run.GetProperty("id").GetGuid();
        var solution = await SolutionAsync(api, runId);
        var chosen = new Dictionary<Guid, HashSet<Guid>>();
        using var scoped = api.Services.CreateScope();
        var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
        var segmentNames = (await db.QuizRunSegments.AsNoTracking().Where(s => s.RunId == runId).ToListAsync()).ToDictionary(s => s.SegmentId, s => s.SegmentName);
        foreach (var question in run.GetProperty("questions").EnumerateArray())
        {
            var id = question.GetProperty("id").GetGuid();
            var name = segmentNames[question.GetProperty("segmentId").GetGuid()];
            var right = answers.Single(a => string.Equals(a.Segment, name, StringComparison.OrdinalIgnoreCase)).Right;
            chosen[id] = right ? solution[id] : [question.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetGuid()).First(o => !solution[id].Contains(o))];
        }

        await AnswerAsync(api, runId, chosen);
        return await SubmitAsync(api, runId);
    }

    [Fact]
    public async Task Passing_everything_completes_the_assignment()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", 2, 1, 1);
        await SegmentAsync(api, "hr", 2, 1, 1);
        var assignment = await AssignAsync(api, Erika);

        var result = await RunAsync(api, assignment, ("sales", true), ("hr", true));

        result.GetProperty("decision").GetString().ShouldBe("passed");
        var item = (await MineAsync(api, Erika)).GetProperty("items").EnumerateArray().Single();
        item.GetProperty("state").GetString().ShouldBe("passed");
        item.GetProperty("completedAt").GetDateTimeOffset().ShouldBe(Start);
        using var again = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", Erika, new { assignmentId = assignment });
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict); // done
    }

    [Fact]
    public async Task One_failed_segment_is_repeated_alone_with_a_new_deadline_and_passing_it_completes()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", 3, 1, 1);
        var hr = await SegmentAsync(api, "hr", 3, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        var clock = api.Services.GetRequiredService<FakeTimeProvider>();
        clock.Advance(TimeSpan.FromDays(3));

        var first = await RunAsync(api, assignment, ("sales", true), ("hr", false));

        first.GetProperty("decision").GetString().ShouldBe("repeatsegments");
        first.GetProperty("repeatSegmentIds").EnumerateArray().Select(e => e.GetGuid()).ShouldBe([hr]);
        first.GetProperty("nextDueOn").GetString().ShouldBe("2026-11-09"); // 26 October + 14 days
        var item = (await MineAsync(api, Erika)).GetProperty("items").EnumerateArray().Single();
        item.GetProperty("state").GetString().ShouldBe("open");
        item.GetProperty("dueOn").GetString().ShouldBe("2026-11-09");
        item.GetProperty("segments").EnumerateArray().Select(s => s.GetProperty("name").GetString()).ShouldBe(["HR"]);

        var second = await RunAsync(api, assignment, ("hr", true));
        second.GetProperty("decision").GetString().ShouldBe("passed");
        (await MineAsync(api, Erika)).GetProperty("items")[0].GetProperty("state").GetString().ShouldBe("passed");
    }

    [Fact]
    public async Task The_erasure_of_a_person_removes_their_obligations_runs_and_answers()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", 2, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await AssignAsync(api, Ben);
        var run = await StartRunAsync(api, assignment);
        await SubmitAsync(api, run.GetProperty("id").GetGuid());

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));

        using var scoped = api.Services.CreateScope();
        var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.QuizAssignments.CountAsync(a => a.EmployeeId == Erika)).ShouldBe(0);
        (await db.QuizRuns.CountAsync(r => r.EmployeeId == Erika)).ShouldBe(0);
        (await db.QuizRunQuestions.CountAsync()).ShouldBe(0);
        (await db.QuizRunOptions.CountAsync()).ShouldBe(0);
        (await db.QuizAssignments.CountAsync(a => a.EmployeeId == Ben)).ShouldBe(1); // somebody else stays
    }

    [Fact]
    public async Task Two_failed_segments_mean_the_whole_quiz_again()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", 3, 1, 1);
        await SegmentAsync(api, "hr", 3, 1, 1);
        await SegmentAsync(api, "it", 3, 1, 1);
        var assignment = await AssignAsync(api, Erika);

        var result = await RunAsync(api, assignment, ("sales", false), ("hr", false), ("it", true));

        result.GetProperty("decision").GetString().ShouldBe("repeatall");
        var item = (await MineAsync(api, Erika)).GetProperty("items").EnumerateArray().Single();
        item.GetProperty("segments").GetArrayLength().ShouldBe(0); // empty: the whole quiz
        item.GetProperty("state").GetString().ShouldBe("open");

        var next = await StartRunAsync(api, assignment);
        next.GetProperty("segments").GetArrayLength().ShouldBe(3);
    }
}
