using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portal.Core;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Quiz;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// Taking the quiz (decision 51, step 2): a run draws n questions per segment into a snapshot (answers without the solution), saves the answers, grades
/// in the service and shows the result with the solution only after the submission.
/// </summary>
public sealed class QuizRunEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid Taker = Erika;

    internal static List<Dictionary<string, object>> Options(int correctIndex, int count = 3) =>
        [.. Enumerable.Range(0, count).Select(i => new Dictionary<string, object> { ["text"] = $"Antwort {i}", ["correct"] = i == correctIndex })];

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PortalApi, List<TestGrant>> Teams = [];

    /// <summary>The team that maintains the questions (Ben) gets the privilege of every segment created so far.</summary>
    internal static void GrantTeam(PortalApi api, string key)
    {
        var grants = Teams.GetOrCreateValue(api);
        grants.Add(TestGrant.Everywhere(QuizSegmentRules.ManagePrivilege(key)));
        api.Grant(Ben, [.. grants]);
    }

    /// <summary>A segment with <paramref name="questions"/> single choice questions (the correct answer is the second one), set up with n and k.</summary>
    internal static async Task<Guid> SegmentAsync(PortalApi api, string key, int questions, int perRun, int threshold)
    {
        using var created = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Hanna, new { key, name = key.ToUpperInvariant() });
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var id = (await DataAsync(created)).GetProperty("id").GetGuid();
        GrantTeam(api, key);
        for (var i = 0; i < questions; i++)
        {
            using var q = await api.SendAsync(HttpMethod.Post, $"/api/quiz/segments/{key}/questions", Ben, new { text = $"{key} Frage {i}", kind = "singlechoice", options = Options(1) });
            q.StatusCode.ShouldBe(HttpStatusCode.Created, await q.Content.ReadAsStringAsync());
        }

        if (perRun > 0)
        {
            using var s = await api.SendAsync(HttpMethod.Put, $"/api/quiz/segments/{key}/settings", Ben, new { questionsPerRun = perRun, passThreshold = threshold });
            s.StatusCode.ShouldBe(HttpStatusCode.OK, await s.Content.ReadAsStringAsync());
        }

        return id;
    }

    internal static async Task<Guid> AssignAsync(PortalApi api, Guid person, Guid[]? scope = null)
    {
        using var scoped = api.Services.CreateScope();
        var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
        var row = new QuizAssignmentRecord
        {
            EmployeeId = person,
            Reason = QuizAssignmentReason.Initial,
            CreatedAt = Start,
            DueOn = DateOnly.FromDateTime(Start.UtcDateTime).AddDays(14),
            ScopeSegmentIds = scope ?? [],
        };
        db.QuizAssignments.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    private static async Task<PortalApi> StartUpAsync(PostgresFixture postgres)
    {
        var api = await StartAsync(postgres);
        api.Grant(Taker, TestGrant.Everywhere(PortalPrivileges.QuizTake));
        return api;
    }

    internal static async Task<JsonElement> StartRunAsync(PortalApi api, Guid assignment, Guid? person = null)
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", person ?? Taker, new { assignmentId = assignment });
        response.StatusCode.ShouldBeOneOf([HttpStatusCode.Created, HttpStatusCode.OK], await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    /// <summary>The ids of the correct options of the questions of a run, read from the database (the API never shows them before the submission).</summary>
    internal static async Task<Dictionary<Guid, HashSet<Guid>>> SolutionAsync(PortalApi api, Guid runId)
    {
        using var scoped = api.Services.CreateScope();
        var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
        var questions = await db.QuizRunQuestions.AsNoTracking().Include(q => q.Options).Where(q => q.RunId == runId).ToListAsync();
        return questions.ToDictionary(q => q.Id, q => q.Options.Where(o => o.IsCorrect).Select(o => o.Id).ToHashSet());
    }

    internal static async Task AnswerAsync(PortalApi api, Guid runId, Dictionary<Guid, HashSet<Guid>> answers, Guid? person = null)
    {
        using var response = await api.SendAsync(HttpMethod.Put, $"/api/quiz/runs/{runId}", person ?? Taker, new
        {
            answers = answers.Select(a => new { questionId = a.Key, optionIds = a.Value }).ToArray(),
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    internal static async Task<JsonElement> SubmitAsync(PortalApi api, Guid runId, Guid? person = null)
    {
        using var response = await api.SendAsync(HttpMethod.Post, $"/api/quiz/runs/{runId}/submit", person ?? Taker);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await DataAsync(response);
    }

    internal static HashSet<Guid> QuestionIds(JsonElement run) => [.. run.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("id").GetGuid())];

    // ------------------------------------------------------------------ start

    [Fact]
    public async Task A_run_draws_n_questions_per_segment_without_showing_the_solution()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 4, perRun: 2, threshold: 1);
        await SegmentAsync(api, "hr", questions: 3, perRun: 1, threshold: 1);
        var assignment = await AssignAsync(api, Taker);

        var run = await StartRunAsync(api, assignment);

        run.GetProperty("questions").GetArrayLength().ShouldBe(3);
        run.GetProperty("segments").EnumerateArray().Select(s => s.GetProperty("asked").GetInt32()).Order().ShouldBe([1, 2]);
        run.GetProperty("submittedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        foreach (var question in run.GetProperty("questions").EnumerateArray())
        {
            question.GetProperty("options").GetArrayLength().ShouldBe(3);
            question.TryGetProperty("grade", out _).ShouldBeFalse();
            foreach (var option in question.GetProperty("options").EnumerateArray())
            {
                option.TryGetProperty("correct", out _).ShouldBeFalse(); // never before the submission
            }
        }
    }

    [Fact]
    public async Task A_segment_that_is_not_set_up_or_not_in_the_scope_is_skipped()
    {
        await using var api = await StartUpAsync(postgres);
        var sales = await SegmentAsync(api, "sales", questions: 3, perRun: 2, threshold: 1);
        await SegmentAsync(api, "hr", questions: 3, perRun: 1, threshold: 1);
        await SegmentAsync(api, "it", questions: 3, perRun: 0, threshold: 0); // n not set: skipped
        var whole = await AssignAsync(api, Taker);
        var onlySales = await AssignAsync(api, Taker, [sales]);

        var full = await StartRunAsync(api, whole);
        var partial = await StartRunAsync(api, onlySales);

        full.GetProperty("segments").GetArrayLength().ShouldBe(2); // sales and hr, not it
        partial.GetProperty("segments").GetArrayLength().ShouldBe(1);
        partial.GetProperty("questions").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Nothing_to_ask_is_a_conflict()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "it", questions: 2, perRun: 0, threshold: 0);
        var assignment = await AssignAsync(api, Taker);

        using var response = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", Taker, new { assignmentId = assignment });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Only_the_person_with_the_right_takes_the_quiz_and_only_their_own_assignment_counts()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 2, perRun: 1, threshold: 1);
        var assignment = await AssignAsync(api, Taker);
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.QuizTake));

        using var noRight = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", Revisor, new { assignmentId = assignment });
        using var anonymous = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", null, new { assignmentId = assignment });
        using var someoneElse = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", Ben, new { assignmentId = assignment });
        using var unknown = await api.SendAsync(HttpMethod.Post, "/api/quiz/runs", Taker, new { assignmentId = Guid.NewGuid() });

        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        someoneElse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Starting_again_resumes_the_unfinished_run()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 6, perRun: 3, threshold: 2);
        var assignment = await AssignAsync(api, Taker);

        var first = await StartRunAsync(api, assignment);
        var again = await StartRunAsync(api, assignment);

        again.GetProperty("id").GetGuid().ShouldBe(first.GetProperty("id").GetGuid());
        QuestionIds(again).ShouldBe(QuestionIds(first), ignoreOrder: true);
    }

    [Fact]
    public async Task The_next_run_does_not_repeat_the_questions_of_the_last_one_when_enough_others_remain()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 4, perRun: 2, threshold: 1);
        var assignment = await AssignAsync(api, Taker);
        var first = await StartRunAsync(api, assignment);
        await SubmitAsync(api, first.GetProperty("id").GetGuid());

        var second = await StartRunAsync(api, assignment);

        second.GetProperty("id").GetGuid().ShouldNotBe(first.GetProperty("id").GetGuid());
        await using var scoped = api.Services.CreateAsyncScope();
        var db = scoped.ServiceProvider.GetRequiredService<PortalDbContext>();
        var firstOrigins = await db.QuizRunQuestions.AsNoTracking().Where(q => q.RunId == first.GetProperty("id").GetGuid()).Select(q => q.QuestionId).ToListAsync();
        var secondOrigins = await db.QuizRunQuestions.AsNoTracking().Where(q => q.RunId == second.GetProperty("id").GetGuid()).Select(q => q.QuestionId).ToListAsync();
        secondOrigins.Intersect(firstOrigins).ShouldBeEmpty();
    }

    // ------------------------------------------------------------------ answers

    [Fact]
    public async Task Answers_are_saved_and_come_back_when_the_run_is_read_again()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 3, perRun: 2, threshold: 1);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();
        var question = run.GetProperty("questions")[0];
        var chosen = question.GetProperty("options")[2].GetProperty("id").GetGuid();

        await AnswerAsync(api, runId, new() { [question.GetProperty("id").GetGuid()] = [chosen] });

        using var read = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{runId}", Taker);
        var again = await DataAsync(read);
        var options = again.GetProperty("questions").EnumerateArray().Single(q => q.GetProperty("id").GetGuid() == question.GetProperty("id").GetGuid()).GetProperty("options");
        options.EnumerateArray().Where(o => o.GetProperty("selected").GetBoolean()).Select(o => o.GetProperty("id").GetGuid()).ShouldBe([chosen]);
    }

    [Fact]
    public async Task Answers_must_belong_to_the_question_and_single_choice_takes_one()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 3, perRun: 2, threshold: 1);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();
        var q0 = run.GetProperty("questions")[0];
        var q1 = run.GetProperty("questions")[1];

        using var foreign = await api.SendAsync(HttpMethod.Put, $"/api/quiz/runs/{runId}", Taker, new
        {
            answers = new[] { new { questionId = q0.GetProperty("id").GetGuid(), optionIds = new[] { q1.GetProperty("options")[0].GetProperty("id").GetGuid() } } },
        });
        using var two = await api.SendAsync(HttpMethod.Put, $"/api/quiz/runs/{runId}", Taker, new
        {
            answers = new[] { new { questionId = q0.GetProperty("id").GetGuid(), optionIds = new[] { q0.GetProperty("options")[0].GetProperty("id").GetGuid(), q0.GetProperty("options")[1].GetProperty("id").GetGuid() } } },
        });
        using var unknown = await api.SendAsync(HttpMethod.Put, $"/api/quiz/runs/{runId}", Taker, new { answers = new[] { new { questionId = Guid.NewGuid(), optionIds = Array.Empty<Guid>() } } });

        foreign.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        two.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Nobody_reads_or_answers_the_run_of_someone_else()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 2, perRun: 1, threshold: 1);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();
        api.Grant(Ben, TestGrant.Everywhere(PortalPrivileges.QuizTake));

        using var read = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{runId}", Ben);
        using var write = await api.SendAsync(HttpMethod.Put, $"/api/quiz/runs/{runId}", Ben, new { answers = Array.Empty<object>() });
        using var submit = await api.SendAsync(HttpMethod.Post, $"/api/quiz/runs/{runId}/submit", Ben);
        using var result = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{runId}/result", Ben);

        foreach (var response in new[] { read, write, submit, result })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    // ------------------------------------------------------------------ submission and result

    [Fact]
    public async Task The_submission_grades_in_the_service_and_the_result_shows_the_solution()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 3, perRun: 3, threshold: 2);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();
        var solution = await SolutionAsync(api, runId);
        var ids = solution.Keys.ToList();
        // two right, one wrong
        var answers = new Dictionary<Guid, HashSet<Guid>> { [ids[0]] = solution[ids[0]], [ids[1]] = solution[ids[1]] };

        await AnswerAsync(api, runId, answers);
        var result = await SubmitAsync(api, runId);

        result.GetProperty("score").GetProperty("correct").GetInt32().ShouldBe(2);
        result.GetProperty("score").GetProperty("asked").GetInt32().ShouldBe(3);
        var segment = result.GetProperty("segments").EnumerateArray().Single();
        segment.GetProperty("correct").GetInt32().ShouldBe(2);
        segment.GetProperty("wrong").GetInt32().ShouldBe(1);
        segment.GetProperty("underReview").GetInt32().ShouldBe(0);
        segment.GetProperty("threshold").GetInt32().ShouldBe(2);
        segment.GetProperty("outcome").GetString().ShouldBe("passed");
        var grades = result.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("grade").GetString()).ToList();
        grades.Count(g => g == "correct").ShouldBe(2);
        grades.Count(g => g == "wrong").ShouldBe(1); // not answered counts as wrong
        result.GetProperty("questions")[0].GetProperty("options").EnumerateArray().Count(o => o.GetProperty("correct").GetBoolean()).ShouldBe(1);

        using var again = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{runId}/result", Taker);
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Too_few_right_answers_fail_the_segment()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 2, perRun: 2, threshold: 2);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();
        var solution = await SolutionAsync(api, runId);

        await AnswerAsync(api, runId, new() { [solution.Keys.First()] = solution.Values.First() });
        var result = await SubmitAsync(api, runId);

        result.GetProperty("segments")[0].GetProperty("outcome").GetString().ShouldBe("failed");
    }

    [Fact]
    public async Task Multiple_choice_counts_only_when_exactly_the_correct_answers_are_chosen()
    {
        await using var api = await StartUpAsync(postgres);
        using var created = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Hanna, new { key = "sales", name = "Sales" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        GrantTeam(api, "sales");
        for (var i = 0; i < 2; i++)
        {
            using var q = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments/sales/questions", Ben, new
            {
                text = $"Mehrfach {i}",
                kind = "multiplechoice",
                options = new[] { new { text = "a", correct = true }, new { text = "b", correct = true }, new { text = "c", correct = false } },
            });
            q.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        (await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Ben, new { questionsPerRun = 2, passThreshold = 1 })).Dispose();
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();
        var solution = await SolutionAsync(api, runId);
        var ids = solution.Keys.ToList();

        await AnswerAsync(api, runId, new() { [ids[0]] = solution[ids[0]], [ids[1]] = [solution[ids[1]].First()] }); // second: only one of two
        var result = await SubmitAsync(api, runId);

        result.GetProperty("score").GetProperty("correct").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task The_result_is_not_there_before_the_submission_and_a_submitted_run_takes_no_more_answers()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 2, perRun: 1, threshold: 1);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        var runId = run.GetProperty("id").GetGuid();

        using var early = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{runId}/result", Taker);
        await SubmitAsync(api, runId);
        using var late = await api.SendAsync(HttpMethod.Put, $"/api/quiz/runs/{runId}", Taker, new { answers = Array.Empty<object>() });
        using var twice = await api.SendAsync(HttpMethod.Post, $"/api/quiz/runs/{runId}/submit", Taker);

        early.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        twice.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_run_is_a_snapshot_later_changes_to_the_question_do_not_change_it()
    {
        await using var api = await StartUpAsync(postgres);
        await SegmentAsync(api, "sales", questions: 1, perRun: 1, threshold: 1);
        var run = await StartRunAsync(api, await AssignAsync(api, Taker));
        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/questions", Ben);
        var questionId = (await DataAsync(list)).EnumerateArray().Single().GetProperty("id").GetGuid();

        (await api.SendAsync(HttpMethod.Put, $"/api/quiz/segments/sales/questions/{questionId}", Ben, new
        {
            text = "Ganz anders",
            kind = "singlechoice",
            options = Options(0),
        })).Dispose();

        using var read = await api.SendAsync(HttpMethod.Get, $"/api/quiz/runs/{run.GetProperty("id").GetGuid()}", Taker);
        (await DataAsync(read)).GetProperty("questions")[0].GetProperty("text").GetString().ShouldBe("sales Frage 0");
    }
}
