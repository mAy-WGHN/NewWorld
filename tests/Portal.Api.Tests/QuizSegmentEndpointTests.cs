using System.Net;
using System.Text.Json;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// Segments and questions of the quiz (decision 51). Every segment has its own privilege <c>quiz-&lt;segment&gt;:manage</c>: a team maintains its own
/// questions and nobody else's. n (questions per run) never exceeds the active questions, k never exceeds n.
/// </summary>
public sealed class QuizSegmentEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Sales = "quiz-sales:manage";
    private const string HrKey = "quiz-hr:manage";

    private static List<Dictionary<string, object>> Options(params (string Text, bool Correct)[] options) =>
        [.. options.Select(o => new Dictionary<string, object> { ["text"] = o.Text, ["correct"] = o.Correct })];

    private static object Question(string text = "Was ist 2+2?", string kind = "singlechoice", bool? isActive = null) => new
    {
        text,
        kind,
        isActive,
        options = Options(("3", false), ("4", true), ("5", false)),
    };

    private static async Task CreateSegmentAsync(PortalApi api, string key, string name)
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Hanna, new { key, name });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> AddQuestionAsync(PortalApi api, Guid person, string key, object? body = null)
    {
        using var response = await api.SendAsync(HttpMethod.Post, $"/api/quiz/segments/{key}/questions", person, body ?? Question());
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await DataAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ErrorOfAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return await ErrorAsync(response);
    }

    private static string FieldOf(JsonElement error) => error.GetProperty("errors")[0].GetProperty("field").GetString()!;

    /// <summary>Erika leads the sales team, Ben the HR team (each only their own segment).</summary>
    private async Task<PortalApi> StartUpAsync()
    {
        var api = await StartAsync(postgres);
        await CreateSegmentAsync(api, "sales", "Sales");
        await CreateSegmentAsync(api, "hr", "Personal");
        api.Grant(Erika, TestGrant.Everywhere(Sales));
        api.Grant(Ben, TestGrant.Everywhere(HrKey));
        return api;
    }

    // ------------------------------------------------------------------ segments

    [Fact]
    public async Task The_administration_creates_segments_and_nobody_else_does()
    {
        await using var api = await StartAsync(postgres);
        api.Grant(Erika, TestGrant.Everywhere(Sales));

        using var team = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Erika, new { key = "sales", name = "Sales" });
        using var anonymous = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", null, new { key = "sales", name = "Sales" });
        using var fine = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Hanna, new { key = "sales", name = "Sales" });

        team.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        fine.StatusCode.ShouldBe(HttpStatusCode.Created);
        var data = await DataAsync(fine);
        data.GetProperty("key").GetString().ShouldBe("sales");
        data.GetProperty("questionsPerRun").GetInt32().ShouldBe(0); // not set up yet: skipped
    }

    [Theory]
    [InlineData("Sales", "Sales", "key")]
    [InlineData("a", "Sales", "key")]
    [InlineData("sales:manage", "Sales", "key")]
    [InlineData("sales", " ", "name")]
    public async Task A_segment_needs_a_safe_key_and_a_name(string key, string name, string field)
    {
        await using var api = await StartAsync(postgres);

        using var response = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Hanna, new { key, name });

        FieldOf(await ErrorOfAsync(response, HttpStatusCode.UnprocessableEntity)).ShouldBe(field);
    }

    [Fact]
    public async Task A_key_exists_once()
    {
        await using var api = await StartUpAsync();

        using var again = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments", Hanna, new { key = "sales", name = "Noch ein Sales" });

        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_team_sees_only_its_own_segments_and_the_administration_sees_all()
    {
        await using var api = await StartUpAsync();
        api.Grant(Hanna, TestGrant.Everywhere(PortalPrivileges.QuizManageSettings));

        async Task<List<string>> KeysAsync(Guid person)
        {
            using var response = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments", person);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return [.. (await DataAsync(response)).EnumerateArray().Select(s => s.GetProperty("key").GetString()!)];
        }

        (await KeysAsync(Erika)).ShouldBe(["sales"]);
        (await KeysAsync(Ben)).ShouldBe(["hr"]);
        (await KeysAsync(Hanna)).ShouldBe(["hr", "sales"], ignoreOrder: true);
        (await KeysAsync(Revisor)).ShouldBeEmpty(); // nothing to maintain: an empty list, no error
    }

    [Fact]
    public async Task The_segment_shows_how_many_questions_there_are_and_what_is_missing()
    {
        await using var api = await StartUpAsync();
        await AddQuestionAsync(api, Erika, "sales");
        await AddQuestionAsync(api, Erika, "sales", Question("Zweite Frage"));

        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments", Erika);
        var sales = (await DataAsync(list)).EnumerateArray().Single();

        sales.GetProperty("activeQuestions").GetInt32().ShouldBe(2);
        sales.GetProperty("totalQuestions").GetInt32().ShouldBe(2);
        sales.GetProperty("notSetUp").GetBoolean().ShouldBeTrue(); // n is still 0: the segment is skipped
    }

    [Fact]
    public async Task The_name_and_the_activity_of_a_segment_are_changed_by_the_administration()
    {
        await using var api = await StartUpAsync();

        using var rename = await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales", Hanna, new { name = "Vertrieb", isActive = false });
        using var team = await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales", Erika, new { name = "Mein Segment", isActive = true });

        rename.StatusCode.ShouldBe(HttpStatusCode.OK, await rename.Content.ReadAsStringAsync());
        (await DataAsync(rename)).GetProperty("name").GetString().ShouldBe("Vertrieb");
        (await DataAsync(rename)).GetProperty("isActive").GetBoolean().ShouldBeFalse();
        team.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ questions

    [Fact]
    public async Task A_team_maintains_the_questions_of_its_segment_with_their_answers()
    {
        await using var api = await StartUpAsync();

        var id = await AddQuestionAsync(api, Erika, "sales", Question("Wie hoch ist der Rabatt?"));

        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/questions", Erika);
        var question = (await DataAsync(list)).EnumerateArray().Single();
        question.GetProperty("id").GetGuid().ShouldBe(id);
        question.GetProperty("text").GetString().ShouldBe("Wie hoch ist der Rabatt?");
        question.GetProperty("kind").GetString().ShouldBe("singlechoice");
        question.GetProperty("options").EnumerateArray().Select(o => (o.GetProperty("text").GetString(), o.GetProperty("correct").GetBoolean()))
            .ShouldBe([("3", false), ("4", true), ("5", false)]);

        using var change = await api.SendAsync(HttpMethod.Put, $"/api/quiz/segments/sales/questions/{id}", Erika, new
        {
            text = "Neu formuliert",
            kind = "multiplechoice",
            options = Options(("a", true), ("b", true), ("c", false)),
        });
        change.StatusCode.ShouldBe(HttpStatusCode.OK, await change.Content.ReadAsStringAsync());
        var changed = await DataAsync(change);
        changed.GetProperty("text").GetString().ShouldBe("Neu formuliert");
        changed.GetProperty("kind").GetString().ShouldBe("multiplechoice");
        changed.GetProperty("options").GetArrayLength().ShouldBe(3);
    }

    [Fact]
    public async Task One_team_cannot_touch_the_questions_of_another()
    {
        await using var api = await StartUpAsync();
        var id = await AddQuestionAsync(api, Erika, "sales");

        using var read = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/questions", Ben);
        using var create = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments/sales/questions", Ben, Question());
        using var change = await api.SendAsync(HttpMethod.Put, $"/api/quiz/segments/sales/questions/{id}", Ben, Question("Gekapert"));
        using var delete = await api.SendAsync(HttpMethod.Delete, $"/api/quiz/segments/sales/questions/{id}", Ben);
        using var settings = await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Ben, new { questionsPerRun = 1, passThreshold = 1 });
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/questions", null);

        foreach (var response in new[] { read, create, change, delete, settings })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_administration_with_the_privilege_of_the_segment_can_step_in_and_an_unknown_segment_is_404()
    {
        await using var api = await StartUpAsync();
        api.Grant(Hanna, TestGrant.Everywhere(Sales), TestGrant.Everywhere(HrKey)); // the placeholder of the administrator covers every segment

        await AddQuestionAsync(api, Hanna, "sales", Question("Von der Administration korrigiert"));

        using var unknown = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/gibt-es-nicht/questions", Hanna);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("  ")]
    public async Task A_question_must_pass_the_rules(string text)
    {
        await using var api = await StartUpAsync();

        using var noText = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments/sales/questions", Erika, Question(text));
        using var noCorrect = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments/sales/questions", Erika, new { text = "Frage", kind = "singlechoice", options = Options(("a", false), ("b", false)) });
        using var twoCorrect = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments/sales/questions", Erika, new { text = "Frage", kind = "singlechoice", options = Options(("a", true), ("b", true)) });
        using var unknownKind = await api.SendAsync(HttpMethod.Post, "/api/quiz/segments/sales/questions", Erika, Question("Frage", "frei"));

        FieldOf(await ErrorOfAsync(noText, HttpStatusCode.UnprocessableEntity)).ShouldBe("text");
        FieldOf(await ErrorOfAsync(noCorrect, HttpStatusCode.UnprocessableEntity)).ShouldBe("options");
        FieldOf(await ErrorOfAsync(twoCorrect, HttpStatusCode.UnprocessableEntity)).ShouldBe("options");
        FieldOf(await ErrorOfAsync(unknownKind, HttpStatusCode.UnprocessableEntity)).ShouldBe("kind");
    }

    [Fact]
    public async Task Multiple_choice_may_have_several_correct_answers()
    {
        await using var api = await StartUpAsync();

        await AddQuestionAsync(api, Erika, "sales", new { text = "Welche stimmen?", kind = "multiplechoice", options = Options(("a", true), ("b", true), ("c", false)) });
    }

    // ------------------------------------------------------------------ n and k

    [Fact]
    public async Task The_number_of_questions_never_exceeds_the_active_questions()
    {
        await using var api = await StartUpAsync();
        for (var i = 0; i < 3; i++)
        {
            await AddQuestionAsync(api, Erika, "sales", Question($"Frage {i}"));
        }

        using var tooMany = await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Erika, new { questionsPerRun = 4, passThreshold = 2 });
        using var tooManyRight = await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Erika, new { questionsPerRun = 3, passThreshold = 4 });
        using var fine = await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Erika, new { questionsPerRun = 3, passThreshold = 2 });

        FieldOf(await ErrorOfAsync(tooMany, HttpStatusCode.UnprocessableEntity)).ShouldBe("questionsPerRun");
        FieldOf(await ErrorOfAsync(tooManyRight, HttpStatusCode.UnprocessableEntity)).ShouldBe("passThreshold");
        fine.StatusCode.ShouldBe(HttpStatusCode.OK, await fine.Content.ReadAsStringAsync());
        var data = await DataAsync(fine);
        data.GetProperty("questionsPerRun").GetInt32().ShouldBe(3);
        data.GetProperty("passThreshold").GetInt32().ShouldBe(2);
        data.GetProperty("notSetUp").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_question_cannot_be_taken_out_when_fewer_than_are_asked_would_be_left_and_can_when_enough_stay()
    {
        await using var api = await StartUpAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            ids.Add(await AddQuestionAsync(api, Erika, "sales", Question($"Frage {i}")));
        }

        (await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Erika, new { questionsPerRun = 3, passThreshold = 2 })).Dispose();

        using var first = await api.SendAsync(HttpMethod.Delete, $"/api/quiz/segments/sales/questions/{ids[0]}", Erika);
        using var second = await api.SendAsync(HttpMethod.Delete, $"/api/quiz/segments/sales/questions/{ids[1]}", Erika);
        using var viaPut = await api.SendAsync(HttpMethod.Put, $"/api/quiz/segments/sales/questions/{ids[2]}", Erika, Question("Frage 2", isActive: false));

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent); // four active, three asked: one can go
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict); // three left, three asked: not further
        viaPut.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments", Erika);
        (await DataAsync(list)).EnumerateArray().Single().GetProperty("activeQuestions").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task A_question_that_was_taken_out_stays_for_the_record_and_can_come_back()
    {
        await using var api = await StartUpAsync();
        var id = await AddQuestionAsync(api, Erika, "sales");
        (await api.SendAsync(HttpMethod.Delete, $"/api/quiz/segments/sales/questions/{id}", Erika)).Dispose();

        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments/sales/questions", Erika);
        var question = (await DataAsync(list)).EnumerateArray().Single();
        question.GetProperty("isActive").GetBoolean().ShouldBeFalse();

        using var back = await api.SendAsync(HttpMethod.Put, $"/api/quiz/segments/sales/questions/{id}", Erika, Question(isActive: true));
        (await DataAsync(back)).GetProperty("isActive").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_small_bank_gets_a_hint_for_the_team()
    {
        await using var api = await StartUpAsync();
        for (var i = 0; i < 5; i++)
        {
            await AddQuestionAsync(api, Erika, "sales", Question($"Frage {i}"));
        }

        (await api.SendAsync(HttpMethod.Put, "/api/quiz/segments/sales/settings", Erika, new { questionsPerRun = 3, passThreshold = 2 })).Dispose();

        using var list = await api.SendAsync(HttpMethod.Get, "/api/quiz/segments", Erika);
        (await DataAsync(list)).EnumerateArray().Single().GetProperty("bankIsSmall").GetBoolean().ShouldBeTrue(); // 5 < 3 x 3
    }
}
