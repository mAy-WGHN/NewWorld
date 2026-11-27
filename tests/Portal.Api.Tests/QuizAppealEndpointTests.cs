using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;
using static Portal.Api.Tests.QuizAssignmentEndpointTests;
using static Portal.Api.Tests.QuizRunEndpointTests;

namespace Portal.Api.Tests;

/// <summary>
/// Appeals against a question (decision 51, step 4): an appeal sets the question to "zu prüfen" (neither right nor wrong), the team of the segment decides,
/// the results are recalculated and the consequences (repetition or completion) only follow once the result is final.
/// </summary>
public sealed class QuizAppealEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static async Task<PortalApi> StartUpAsync(PostgresFixture postgres)
    {
        var api = await StartAsync(postgres);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        return api;
    }

    private static async Task<HttpResponseMessage> AppealAsync(PortalApi api, JsonElement result, string segmentName, string? reason = "Die Frage ist missverständlich.", Guid? person = null)
    {
        var question = result.GetProperty("questions").EnumerateArray().First(q => q.GetProperty("grade").GetString() == "wrong" && SegmentOf(result, q) == segmentName);
        return await api.SendAsync(HttpMethod.Post, $"/api/quiz/runs/{result.GetProperty("runId").GetGuid()}/questions/{question.GetProperty("id").GetGuid()}/appeal", person ?? Erika, new { reason });
    }

    private static string SegmentOf(JsonElement result, JsonElement question)
    {
        var id = question.GetProperty("segmentId").GetGuid();
        return result.GetProperty("segments").EnumerateArray().First(s => s.GetProperty("segmentId").GetGuid() == id).GetProperty("name").GetString()!.ToLowerInvariant();
    }

    private static async Task<JsonElement> ResultAsync(PortalApi api, Guid runId, Guid? person = null)
    {
        using var response = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{runId}/result", person ?? Erika);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static async Task<JsonElement> OpenAppealsAsync(PortalApi api, string key, Guid? person = null)
    {
        using var response = await api.SendAsync(HttpMethod.Get, $"/api/quiz/segments/{key}/appeals", person ?? Ben);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static Task<HttpResponseMessage> DecideAsync(PortalApi api, string key, Guid appeal, bool accept, string? reason, Guid? person = null) =>
        api.SendAsync(HttpMethod.Post, $"/api/quiz/segments/{key}/appeals/{appeal}/decide", person ?? Ben, new { accept, reason });

    /// <summary>One segment (n = 1, k = 1) failed with the only question wrong: the person has appealed.</summary>
    private static async Task<(JsonElement Result, Guid Assignment)> FailedAsync(PortalApi api)
    {
        await SegmentAsync(api, "sales", 3, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        return (await RunAsync(api, assignment, ("sales", false)), assignment);
    }

    [Fact]
    public async Task An_appeal_sets_the_question_to_under_review_and_the_result_to_open()
    {
        await using var api = await StartUpAsync(postgres);
        var (failed, _) = await FailedAsync(api);
        failed.GetProperty("segments")[0].GetProperty("outcome").GetString().ShouldBe("failed");

        using var appeal = await AppealAsync(api, failed, "sales");
        appeal.StatusCode.ShouldBe(HttpStatusCode.Created, await appeal.Content.ReadAsStringAsync());

        var result = await ResultAsync(api, failed.GetProperty("runId").GetGuid());
        var segment = result.GetProperty("segments")[0];
        segment.GetProperty("underReview").GetInt32().ShouldBe(1);
        segment.GetProperty("wrong").GetInt32().ShouldBe(0); // neither right nor wrong
        segment.GetProperty("correct").GetInt32().ShouldBe(0);
        segment.GetProperty("outcome").GetString().ShouldBe("open");
        result.GetProperty("decision").GetString().ShouldBe("undecided");
        var question = result.GetProperty("questions")[0];
        question.GetProperty("grade").GetString().ShouldBe("underreview");
        question.GetProperty("appeal").GetProperty("state").GetString().ShouldBe("open");
        question.GetProperty("appeal").GetProperty("reason").GetString().ShouldBe("Die Frage ist missverständlich.");
    }

    [Fact]
    public async Task Only_a_wrong_question_of_the_own_submitted_run_can_be_appealed_once_and_with_a_reason()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", 3, 2, 1);
        var assignment = await AssignAsync(api, Erika);
        var run = await StartRunAsync(api, assignment);
        var runId = run.GetProperty("id").GetGuid();
        var firstQuestion = run.GetProperty("questions")[0].GetProperty("id").GetGuid();

        using var early = await api.SendAsync(HttpMethod.Post, $"/api/quiz/runs/{runId}/questions/{firstQuestion}/appeal", Erika, new { reason = "zu früh" });
        early.StatusCode.ShouldBe(HttpStatusCode.Conflict); // not submitted yet

        var solution = await SolutionAsync(api, runId);
        var ids = solution.Keys.ToList();
        await AnswerAsync(api, runId, new() { [ids[0]] = solution[ids[0]] }); // one right, one left open = wrong
        var result = await SubmitAsync(api, runId);
        var right = result.GetProperty("questions").EnumerateArray().First(q => q.GetProperty("grade").GetString() == "correct").GetProperty("id").GetGuid();
        var wrong = result.GetProperty("questions").EnumerateArray().First(q => q.GetProperty("grade").GetString() == "wrong").GetProperty("id").GetGuid();
        string Url(Guid question) => $"/api/quiz/runs/{runId}/questions/{question}/appeal";

        using var correct = await api.SendAsync(HttpMethod.Post, Url(right), Erika, new { reason = "grundlos" });
        using var noReason = await api.SendAsync(HttpMethod.Post, Url(wrong), Erika, new { reason = " " });
        using var unknown = await api.SendAsync(HttpMethod.Post, Url(Guid.NewGuid()), Erika, new { reason = "x" });
        using var ok = await api.SendAsync(HttpMethod.Post, Url(wrong), Erika, new { reason = "Nicht eindeutig." });
        using var twice = await api.SendAsync(HttpMethod.Post, Url(wrong), Erika, new { reason = "noch einmal" });
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        using var someoneElse = await api.SendAsync(HttpMethod.Post, Url(wrong), Ben, new { reason = "fremd" });
        using var anonymous = await api.SendAsync(HttpMethod.Post, Url(wrong), null, new { reason = "anonym" });

        correct.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        noReason.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        ok.StatusCode.ShouldBe(HttpStatusCode.Created);
        twice.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        someoneElse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_appeal_period_ends_after_the_set_days()
    {
        await using var api = await StartUpAsync(postgres);
        var (failed, _) = await FailedAsync(api);
        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromDays(15)); // default appeal period: 14 days

        using var late = await AppealAsync(api, failed, "sales");

        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task The_team_of_the_segment_sees_the_open_appeals_of_its_own_segment_only()
    {
        await using var api = await StartUpAsync(postgres);
        var (failed, _) = await FailedAsync(api);
        (await AppealAsync(api, failed, "sales")).Dispose();
        await SegmentAsync(api, "hr", 2, 1, 1); // Ben is the team of both
        api.Grant(Revisor, TestGrant.Everywhere(QuizSegmentRulesKey("hr")));

        var list = await OpenAppealsAsync(api, "sales");
        var item = list.EnumerateArray().Single();
        item.GetProperty("questionText").GetString().ShouldStartWith("sales Frage");
        item.GetProperty("reason").GetString().ShouldBe("Die Frage ist missverständlich.");
        item.GetProperty("personName").GetString().ShouldBe("Erika Mustermann");
        item.GetProperty("options").GetArrayLength().ShouldBe(3);
        item.GetProperty("options").EnumerateArray().Count(o => o.GetProperty("correct").GetBoolean()).ShouldBe(1);
        (await OpenAppealsAsync(api, "hr", Revisor)).GetArrayLength().ShouldBe(0);

        using var otherTeam = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/appeals", Revisor);
        using var unknown = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/gibt-es-nicht/appeals", Ben);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/appeals", null);
        otherTeam.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static string QuizSegmentRulesKey(string key) => Portal.Core.Quiz.QuizSegmentRules.ManagePrivilege(key);

    [Fact]
    public async Task An_accepted_appeal_counts_as_right_and_completes_the_quiz_when_that_passes_the_segment()
    {
        await using var api = await StartUpAsync(postgres);
        var (failed, assignment) = await FailedAsync(api);
        (await AppealAsync(api, failed, "sales")).Dispose();
        var appealId = (await OpenAppealsAsync(api, "sales")).EnumerateArray().Single().GetProperty("id").GetGuid();

        using var decided = await DecideAsync(api, "sales", appealId, accept: true, reason: null);
        decided.StatusCode.ShouldBe(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());

        var result = await ResultAsync(api, failed.GetProperty("runId").GetGuid());
        result.GetProperty("segments")[0].GetProperty("outcome").GetString().ShouldBe("passed");
        result.GetProperty("decision").GetString().ShouldBe("passed");
        result.GetProperty("questions")[0].GetProperty("grade").GetString().ShouldBe("correct");
        result.GetProperty("questions")[0].GetProperty("appeal").GetProperty("state").GetString().ShouldBe("accepted");
        using var mine = await api.SendAsync(HttpMethod.Get, "/api/quiz/me", Erika);
        (await DataAsync(mine)).GetProperty("items")[0].GetProperty("state").GetString().ShouldBe("passed");
        (await OpenAppealsAsync(api, "sales")).GetArrayLength().ShouldBe(0);
        assignment.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task A_rejected_appeal_needs_a_reason_counts_as_wrong_and_the_repetition_stays()
    {
        await using var api = await StartUpAsync(postgres);
        var (failed, _) = await FailedAsync(api);
        (await AppealAsync(api, failed, "sales")).Dispose();
        var appealId = (await OpenAppealsAsync(api, "sales")).EnumerateArray().Single().GetProperty("id").GetGuid();

        using var noReason = await DecideAsync(api, "sales", appealId, accept: false, reason: null);
        using var rejected = await DecideAsync(api, "sales", appealId, accept: false, reason: "Die Antwort steht eindeutig im Handbuch.");
        using var again = await DecideAsync(api, "sales", appealId, accept: true, reason: null);

        noReason.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        rejected.StatusCode.ShouldBe(HttpStatusCode.OK);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var result = await ResultAsync(api, failed.GetProperty("runId").GetGuid());
        result.GetProperty("questions")[0].GetProperty("grade").GetString().ShouldBe("wrong");
        result.GetProperty("questions")[0].GetProperty("appeal").GetProperty("decisionReason").GetString().ShouldBe("Die Antwort steht eindeutig im Handbuch.");
        result.GetProperty("decision").GetString().ShouldBe("repeatsegments");
        using var mine = await api.SendAsync(HttpMethod.Get, "/api/quiz/me", Erika);
        (await DataAsync(mine)).GetProperty("items")[0].GetProperty("state").GetString().ShouldBe("open");
    }

    [Fact]
    public async Task Only_the_team_of_the_segment_decides()
    {
        await using var api = await StartUpAsync(postgres);
        var (failed, _) = await FailedAsync(api);
        (await AppealAsync(api, failed, "sales")).Dispose();
        var appealId = (await OpenAppealsAsync(api, "sales")).EnumerateArray().Single().GetProperty("id").GetGuid();

        using var other = await DecideAsync(api, "sales", appealId, true, null, Revisor);
        using var wrongSegment = await DecideAsync(api, "hr", appealId, true, null);
        using var unknown = await DecideAsync(api, "sales", Guid.NewGuid(), true, null);

        other.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        wrongSegment.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_open_appeal_holds_back_the_consequences_and_a_decision_recalculates_them()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", 3, 1, 1);
        await SegmentAsync(api, "hr", 3, 1, 1);
        var hr = (await ListSegmentIdAsync(api, "hr"));
        var assignment = await AssignAsync(api, Erika);

        var failed = await RunAsync(api, assignment, ("sales", false), ("hr", false));
        failed.GetProperty("decision").GetString().ShouldBe("repeatall"); // two failed: everything again

        (await AppealAsync(api, failed, "sales")).Dispose();
        var open = await ResultAsync(api, failed.GetProperty("runId").GetGuid());
        open.GetProperty("decision").GetString().ShouldBe("undecided"); // sales open, hr failed: could still be one

        var appealId = (await OpenAppealsAsync(api, "sales")).EnumerateArray().Single().GetProperty("id").GetGuid();
        (await DecideAsync(api, "sales", appealId, accept: true, reason: null)).Dispose();

        var final = await ResultAsync(api, failed.GetProperty("runId").GetGuid());
        final.GetProperty("decision").GetString().ShouldBe("repeatsegments"); // only hr is left
        final.GetProperty("repeatSegmentIds").EnumerateArray().Select(e => e.GetGuid()).ShouldBe([hr]);
        using var mine = await api.SendAsync(HttpMethod.Get, "/api/quiz/me", Erika);
        (await DataAsync(mine)).GetProperty("items")[0].GetProperty("segments").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([hr]);
    }

    private static async Task<Guid> ListSegmentIdAsync(PortalApi api, string key)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments", Hanna);
        return (await DataAsync(response)).EnumerateArray().Single(s => s.GetProperty("key").GetString() == key).GetProperty("id").GetGuid();
    }
}
