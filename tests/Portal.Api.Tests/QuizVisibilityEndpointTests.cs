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
/// Who sees what of the quiz (decision 51, step 5): supervisors the status only, special roles the scores, district leaders always the status of their
/// district, a team the statistics of its own segment, and sharing the failed segments with the store manager.
/// </summary>
public sealed class QuizVisibilityEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid District = Guid.Parse("00000000-0000-0000-0000-0000000d1600");

    /// <summary>Erika (store A) and Ben (store B) take the quiz; Revisor sees the status of store A, It the scores of store A.</summary>
    private async Task<PortalApi> StartUpAsync()
    {
        var api = await StartAsync(postgres);
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        api.Grant(Revisor, new TestGrant(PortalPrivileges.QuizReadStatus, StoreIds: [StoreA]));
        api.Grant(It, new TestGrant(PortalPrivileges.QuizReadScores, StoreIds: [StoreA]));
        return api;
    }

    private static async Task<JsonElement> PeopleAsync(PortalApi api, Guid person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/quiz/people", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    private static JsonElement Of(JsonElement people, Guid employee) => people.EnumerateArray().Single(p => p.GetProperty("employeeId").GetGuid() == employee);

    [Fact]
    public async Task A_supervisor_sees_the_status_of_the_people_in_reach_but_no_points()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 2, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await AssignAsync(api, Revisor);
        await RunAsync(api, assignment, ("sales", true));

        var people = await PeopleAsync(api, Revisor);

        var erika = Of(people, Erika);
        erika.GetProperty("status").GetString().ShouldBe("done");
        erika.GetProperty("score").ValueKind.ShouldBe(JsonValueKind.Null); // status only
        Of(people, Revisor).GetProperty("status").GetString().ShouldBe("open");
        people.EnumerateArray().Any(p => p.GetProperty("employeeId").GetGuid() == Ben).ShouldBeFalse(); // store B is out of reach
    }

    [Fact]
    public async Task Open_turns_overdue_after_the_due_date_and_nobody_is_none()
    {
        await using var api = await StartUpAsync();
        await AssignAsync(api, Erika);
        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromDays(15));

        var people = await PeopleAsync(api, Revisor);

        Of(people, Erika).GetProperty("status").GetString().ShouldBe("overdue");
        Of(people, Revisor).GetProperty("status").GetString().ShouldBe("none");
    }

    [Fact]
    public async Task The_special_role_sees_the_scores_in_its_reach_total_and_per_segment_without_the_questions()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 2, 1, 1);
        await SegmentAsync(api, "hr", 2, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await RunAsync(api, assignment, ("sales", true), ("hr", false));

        var people = await PeopleAsync(api, It);

        var score = Of(people, Erika).GetProperty("score");
        score.GetProperty("correct").GetInt32().ShouldBe(1);
        score.GetProperty("asked").GetInt32().ShouldBe(2);
        score.GetProperty("segments").EnumerateArray().Select(s => (s.GetProperty("name").GetString(), s.GetProperty("outcome").GetString()))
            .ShouldBe([("HR", "failed"), ("SALES", "passed")], ignoreOrder: true);
        score.TryGetProperty("questions", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Without_a_right_and_a_district_nobody_sees_the_people()
    {
        await using var api = await StartUpAsync();

        using var none = await api.SendAsync(HttpMethod.Get, "/api/quiz/people", Ben);
        using var taker = await api.SendAsync(HttpMethod.Get, "/api/quiz/people", Erika);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/quiz/people", null);

        none.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        taker.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_district_leader_always_sees_the_status_of_the_district_without_any_right()
    {
        await using var api = await StartUpAsync();
        var structure = new
        {
            districts = new object[] { new { id = District, name = "Süd", leaderIds = new[] { Ben } } },
            regions = Array.Empty<object>(),
            stores = new object[] { new { storeId = StoreA, districtId = District, regionId = (Guid?)null } },
        };
        (await api.SendAsync(HttpMethod.Put, "/api/logbook/structure", Hanna, structure)).Dispose();
        await AssignAsync(api, Erika);

        var people = await PeopleAsync(api, Ben);

        Of(people, Erika).GetProperty("status").GetString().ShouldBe("open");
        Of(people, Erika).GetProperty("score").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    // ------------------------------------------------------------------ share failures

    [Fact]
    public async Task A_team_shows_the_store_manager_the_failed_segments_of_its_own_and_no_details()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 2, 1, 1);
        await SegmentAsync(api, "hr", 2, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await RunAsync(api, assignment, ("sales", false), ("hr", false));
        // Ben is the team of both segments; the right to share is limited to store A
        api.Grant(Ben, TestGrant.Everywhere(Portal.Core.Quiz.QuizSegmentRules.ManagePrivilege("sales")), TestGrant.Everywhere(Portal.Core.Quiz.QuizSegmentRules.ManagePrivilege("hr")), new TestGrant(PortalPrivileges.QuizShareFailures, StoreIds: [StoreA]));

        using var share = await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Ben, new { });
        share.StatusCode.ShouldBe(HttpStatusCode.OK, await share.Content.ReadAsStringAsync());
        (await DataAsync(share)).GetProperty("shared").EnumerateArray().Select(e => e.GetString()).ShouldBe(["HR", "SALES"], ignoreOrder: true);

        var seen = Of(await PeopleAsync(api, Revisor), Erika);
        seen.GetProperty("sharedFailedSegments").EnumerateArray().Select(e => e.GetString()).ShouldBe(["HR", "SALES"], ignoreOrder: true);
        seen.GetProperty("score").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Without_a_share_the_failed_segments_stay_hidden_and_a_team_shares_only_its_own()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 2, 1, 1);
        await SegmentAsync(api, "hr", 2, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await RunAsync(api, assignment, ("sales", false), ("hr", false));
        api.Grant(Ben, TestGrant.Everywhere(Portal.Core.Quiz.QuizSegmentRules.ManagePrivilege("sales")), new TestGrant(PortalPrivileges.QuizShareFailures, StoreIds: [StoreA]));

        Of(await PeopleAsync(api, Revisor), Erika).GetProperty("sharedFailedSegments").GetArrayLength().ShouldBe(0);

        using var share = await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Ben, new { });
        (await DataAsync(share)).GetProperty("shared").EnumerateArray().Select(e => e.GetString()).ShouldBe(["SALES"]); // not hr

        Of(await PeopleAsync(api, Revisor), Erika).GetProperty("sharedFailedSegments").EnumerateArray().Select(e => e.GetString()).ShouldBe(["SALES"]);
    }

    [Fact]
    public async Task Sharing_follows_the_reach_the_failed_segments_and_ends_with_the_next_passed_quiz()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 3, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await RunAsync(api, assignment, ("sales", false));
        api.Grant(Ben, TestGrant.Everywhere(Portal.Core.Quiz.QuizSegmentRules.ManagePrivilege("sales")), new TestGrant(PortalPrivileges.QuizShareFailures, StoreIds: [StoreB]));

        using var outOfReach = await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Ben, new { }); // Erika: store A
        using var noRight = await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Revisor, new { });
        using var anonymous = await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", null, new { });
        outOfReach.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        api.Grant(Ben, TestGrant.Everywhere(Portal.Core.Quiz.QuizSegmentRules.ManagePrivilege("sales")), TestGrant.Everywhere(PortalPrivileges.QuizShareFailures));
        (await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Ben, new { })).Dispose();
        Of(await PeopleAsync(api, Revisor), Erika).GetProperty("sharedFailedSegments").GetArrayLength().ShouldBe(1);

        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromHours(1));
        await RunAsync(api, assignment, ("sales", true)); // passes: the share ends
        Of(await PeopleAsync(api, Revisor), Erika).GetProperty("sharedFailedSegments").GetArrayLength().ShouldBe(0);

        using var nothing = await api.SendAsync(HttpMethod.Post, $"/api/quiz/people/{Erika}/share-failures", Ben, new { });
        nothing.StatusCode.ShouldBe(HttpStatusCode.Conflict); // nothing failed to share
    }

    // ------------------------------------------------------------------ statistics

    [Fact]
    public async Task The_team_sees_which_questions_are_often_wrong_in_its_own_segment_only()
    {
        await using var api = await StartUpAsync();
        await SegmentAsync(api, "sales", 1, 1, 1);
        await SegmentAsync(api, "hr", 1, 1, 1);
        var assignment = await AssignAsync(api, Erika);
        await RunAsync(api, assignment, ("sales", false), ("hr", true));

        using var response = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/statistics", Ben);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var stats = await DataAsync(response);
        stats.GetProperty("runs").GetInt32().ShouldBe(1);
        var question = stats.GetProperty("questions").EnumerateArray().Single();
        question.GetProperty("asked").GetInt32().ShouldBe(1);
        question.GetProperty("wrong").GetInt32().ShouldBe(1);
        question.GetProperty("wrongRate").GetDouble().ShouldBe(1.0, 0.0001);
        question.GetProperty("text").GetString().ShouldStartWith("sales");

        using var other = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/statistics", Revisor);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/statistics", null);
        other.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
