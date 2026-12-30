using Microsoft.Extensions.Hosting;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Notifications.Contracts;
using Portal.Core;
using Portal.Core.Quiz;
using Portal.Infrastructure;
using Portal.Infrastructure.Messaging;
using Portal.Infrastructure.Quiz;
using Portal.Infrastructure.Trainings;
using Shared.Infrastructure.Messaging;
using Shared.Messaging;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The trainings (decision 56): additional quizzes with a PDF that is read first. Ben and Ingo are in the role "Personalabteilung" (HR), Rita in "Revision", all three may create
/// trainings; Erika takes them; Hanna is the administration (all privileges). The clock is Friday 2026-10-23, 12:00 UTC.
/// </summary>
public sealed class TrainingEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n");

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

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        await HasRoleAsync(api, Ben, "Personalabteilung");
        await HasRoleAsync(api, It, "Personalabteilung");
        await HasRoleAsync(api, Revisor, "Revision");
        foreach (var person in new[] { Ben, It, Revisor })
        {
            api.Grant(person, TestGrant.Everywhere(PortalPrivileges.TrainingCreate), TestGrant.Everywhere(PortalPrivileges.TrainingTake));
        }

        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.TrainingTake));
        return api;
    }

    [Fact]
    public async Task The_statistic_of_the_trainings_needs_its_own_privilege_and_shows_the_trainings_of_the_own_roles()
    {
        var api = await StartedAsync();
        var hr = await CreateCourseAsync(api, Ben, Course("Gesundheitsbelehrung", "Personalabteilung"));
        await CreateCourseAsync(api, Revisor, Course("Revisionsschulung", "Revision"));
        await HasRoleAsync(api, Erika, "Personalabteilung");
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.TrainingReadResults)); // may read the results, may not maintain

        await SendAsync(api, HttpMethod.Get, "/api/trainings/results", Hanna, expected: HttpStatusCode.OK); // the administration
        await SendAsync(api, HttpMethod.Get, "/api/trainings/results", null, expected: HttpStatusCode.Unauthorized);
        var ofErika = (await SendAsync(api, HttpMethod.Get, "/api/trainings/results", Erika, expected: HttpStatusCode.OK)).EnumerateArray().ToList();
        ofErika.Select(c => c.GetProperty("name").GetString()).ShouldBe(["Gesundheitsbelehrung"]); // only the training of her role
        ofErika[0].GetProperty("participants").GetProperty("assigned").GetInt32().ShouldBe(0);

        // a holder of neither privilege
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.TrainingTake));
        await SendAsync(api, HttpMethod.Get, "/api/trainings/results", Erika, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, $"/api/trainings/{hr}/participants.csv", Erika, expected: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_proof_as_a_file_is_also_for_the_statistic_privilege_but_only_for_the_trainings_of_the_own_roles()
    {
        var api = await StartedAsync();
        var hr = await CreateCourseAsync(api, Ben, Course("Gesundheitsbelehrung", "Personalabteilung"));
        var audit = await CreateCourseAsync(api, Revisor, Course("Revisionsschulung", "Revision"));
        await HasRoleAsync(api, Erika, "Personalabteilung");
        api.Grant(Erika, TestGrant.Everywhere(PortalPrivileges.TrainingReadResults));

        (await api.SendAsync(HttpMethod.Get, $"/api/trainings/{hr}/participants.csv", Erika)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await api.SendAsync(HttpMethod.Get, $"/api/trainings/{audit}/participants.csv", Erika)).StatusCode.ShouldBe(HttpStatusCode.Forbidden); // not her role
        (await api.SendAsync(HttpMethod.Get, $"/api/trainings/{Guid.NewGuid()}/participants.csv", Erika)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_hourly_round_reminds_once_a_week_before_the_due_date()
    {
        var api = await StartedAsync();
        await AssignedAsync(api);
        var round = api.Services.GetServices<IHostedService>().OfType<TrainingBackgroundService>().Single();
        api.Services.GetRequiredService<FakeTimeProvider>().Advance(TimeSpan.FromDays(7) - TimeSpan.FromHours(1)); // 14 days due: a week left

        await round.RunOnceAsync(CancellationToken.None);
        await round.RunOnceAsync(CancellationToken.None);

        (await NotificationsAsync(api, "portal.training-reminder.employee")).ShouldHaveSingleItem().RecipientEmployeeIds.ShouldBe([Erika]);
    }

    private static object Course(string name = "Gesundheitsbelehrung", string role = "Personalabteilung", int perRun = 0, int threshold = 0, int dueDays = 14, int refresh = 0, bool onHire = true) =>
        new { name, description = "Pflichtschulung", ownerRole = role, questionsPerRun = perRun, passThreshold = threshold, dueDays, refreshMonths = refresh, assignOnHire = onHire };

    private static object Question(string text = "Wie oft wäscht man sich die Hände?", bool multiple = false) => new
    {
        text,
        kind = multiple ? "multiplechoice" : "singlechoice",
        options = multiple
            ? new[] { new { text = "Vor dem Essen", correct = true }, new { text = "Nach dem WC", correct = true }, new { text = "Nie", correct = false } }
            : new[] { new { text = "Regelmäßig", correct = true }, new { text = "Nie", correct = false }, new { text = "Einmal im Jahr", correct = false } },
    };

    private static async Task<Guid> CreateCourseAsync(PortalApi api, Guid by, object? body = null) =>
        (await SendAsync(api, HttpMethod.Post, "/api/trainings", by, body ?? Course(), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static async Task AddQuestionsAsync(PortalApi api, Guid course, Guid by, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/questions", by, Question($"Frage {i + 1}", multiple: i % 2 == 1), HttpStatusCode.Created);
        }
    }

    private static async Task UploadPdfAsync(PortalApi api, Guid course, Guid by)
    {
        using var response = await api.UploadFileAsync($"/api/trainings/{course}/document", by, Pdf, "Belehrung.pdf");
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    /// <summary>A course with PDF and <paramref name="questions"/> questions, n = 2 and k = 2, assigned to Erika; returns the course and her assignment.</summary>
    private static async Task<(Guid Course, Guid Assignment)> AssignedAsync(PortalApi api, int questions = 3, int perRun = 2, int threshold = 2)
    {
        var course = await CreateCourseAsync(api, Ben);
        await UploadPdfAsync(api, course, Ben);
        await AddQuestionsAsync(api, course, Ben, questions);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { questionsPerRun = perRun, passThreshold = threshold }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);
        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        return (course, mine.GetProperty("assignmentId").GetGuid());
    }

    private static async Task<List<SendNotification>> NotificationsAsync(PortalApi api, string template) =>
        [.. (await api.OutboxAsync()).Where(m => m.MessageType == nameof(SendNotification)).Select(m => MessageJson.Deserialize<SendNotification>(m.Payload)).Where(n => n.TemplateKey == template)];

    /// <summary>Answers a run: right answers (from the questions the team sees) or the wrong ones; returns the run after the submission.</summary>
    private static async Task<JsonElement> TakeAsync(PortalApi api, Guid course, JsonElement run, bool right)
    {
        var questions = (await SendAsync(api, HttpMethod.Get, $"/api/trainings/{course}/questions", Ben, expected: HttpStatusCode.OK)).EnumerateArray().ToList();
        var answers = new List<object>();
        foreach (var asked in run.GetProperty("questions").EnumerateArray())
        {
            var known = questions.Single(q => q.GetProperty("id").GetGuid() == asked.GetProperty("id").GetGuid());
            var correct = known.GetProperty("options").EnumerateArray().Where(o => o.GetProperty("correct").GetBoolean()).Select(o => o.GetProperty("text").GetString()).ToHashSet();
            var chosen = asked.GetProperty("options").EnumerateArray().Where(o => correct.Contains(o.GetProperty("text").GetString()) == right).Select(o => o.GetProperty("id").GetGuid()).ToList();
            answers.Add(new { questionId = asked.GetProperty("id").GetGuid(), optionIds = known.GetProperty("kind").GetString() == "singlechoice" ? chosen.Take(1).ToList() : chosen });
        }

        var id = run.GetProperty("id").GetGuid();
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/runs/{id}", Erika, new { answers }, HttpStatusCode.OK);
        return await SendAsync(api, HttpMethod.Post, $"/api/trainings/runs/{id}/submit", Erika, expected: HttpStatusCode.OK);
    }

    // ------------------------------------------------------------------ creating and maintaining

    [Fact]
    public async Task A_role_of_the_head_office_creates_a_training_for_one_of_its_own_roles_only()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/trainings", Erika, Course(), HttpStatusCode.Forbidden); // takes trainings, does not create them
        await SendAsync(api, HttpMethod.Post, "/api/trainings", null, Course(), HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(role: "Revision"), HttpStatusCode.UnprocessableEntity); // not Ben's role
        await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(role: "Public User"), HttpStatusCode.UnprocessableEntity); // everybody has it
        await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(name: " "), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(dueDays: 0), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(refresh: 500), HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(perRun: 2, threshold: 1), HttpStatusCode.UnprocessableEntity); // no questions yet
        var created = await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, Course(), HttpStatusCode.Created);
        created.GetProperty("ownerRole").GetString().ShouldBe("Personalabteilung");
        created.GetProperty("hasContent").GetBoolean().ShouldBeFalse();
        await SendAsync(api, HttpMethod.Post, "/api/trainings", It, Course(name: "gesundheitsbelehrung"), HttpStatusCode.Conflict); // the name is taken (case does not matter)

        var roles = await SendAsync(api, HttpMethod.Get, "/api/trainings/roles", Ben, expected: HttpStatusCode.OK);
        roles.EnumerateArray().Select(r => r.GetString()).ShouldBe(["Personalabteilung"]);
        await SendAsync(api, HttpMethod.Get, "/api/trainings/roles", Erika, expected: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_role_that_created_a_training_maintains_it_and_nobody_of_another_role_except_the_administration()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben);

        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", It, new { description = "Ingo war es" }, HttpStatusCode.OK); // same role
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Revisor, new { description = "x" }, HttpStatusCode.Forbidden); // another role
        await SendAsync(api, HttpMethod.Get, $"/api/trainings/{course}/questions", Revisor, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/questions", Revisor, Question(), HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Revisor, new { employeeIds = new[] { Erika } }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, $"/api/trainings/{course}/participants", Revisor, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{Guid.NewGuid()}", Ben, new { description = "x" }, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Hanna, new { description = "Die Verwaltung" }, HttpStatusCode.OK);

        (await SendAsync(api, HttpMethod.Get, "/api/trainings/manage", It, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(1);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/manage", Revisor, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0); // the training of HR is not listed for Revision
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/manage", Hanna, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(1);

        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { ownerRole = "Revision" }, HttpStatusCode.UnprocessableEntity); // cannot hand it to a role they do not have
    }

    [Fact]
    public async Task Questions_follow_the_rules_of_the_quiz_and_n_never_exceeds_the_active_ones()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben);
        var url = $"/api/trainings/{course}/questions";

        await SendAsync(api, HttpMethod.Post, url, Ben, new { text = "", kind = "singlechoice", options = new[] { new { text = "a", correct = true }, new { text = "b", correct = false } } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, url, Ben, new { text = "F", kind = "singlechoice", options = new[] { new { text = "a", correct = true }, new { text = "b", correct = true } } }, HttpStatusCode.UnprocessableEntity); // two right for single
        await SendAsync(api, HttpMethod.Post, url, Ben, new { text = "F", kind = "multiplechoice", options = new[] { new { text = "a", correct = false }, new { text = "b", correct = false } } }, HttpStatusCode.UnprocessableEntity); // none right
        await SendAsync(api, HttpMethod.Post, url, Ben, new { text = "F", kind = "singlechoice", options = new[] { new { text = "a", correct = true } } }, HttpStatusCode.UnprocessableEntity); // one answer
        await SendAsync(api, HttpMethod.Post, url, Ben, new { text = "F", kind = "weird", options = new[] { new { text = "a", correct = true }, new { text = "b", correct = false } } }, HttpStatusCode.UnprocessableEntity);
        await AddQuestionsAsync(api, course, Ben, 2);

        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { questionsPerRun = 3, passThreshold = 2 }, HttpStatusCode.UnprocessableEntity); // only two active
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { questionsPerRun = 2, passThreshold = 3 }, HttpStatusCode.UnprocessableEntity); // k above n
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { questionsPerRun = 2, passThreshold = 2 }, HttpStatusCode.OK);

        var questions = (await SendAsync(api, HttpMethod.Get, url, Ben, expected: HttpStatusCode.OK)).EnumerateArray().ToList();
        questions.Count.ShouldBe(2);
        questions[0].GetProperty("options").EnumerateArray().Any(o => o.GetProperty("correct").GetBoolean()).ShouldBeTrue(); // the team sees the solution
        await SendAsync(api, HttpMethod.Delete, $"{url}/{questions[0].GetProperty("id").GetGuid()}", Ben, null, HttpStatusCode.Conflict); // would leave fewer than asked
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { questionsPerRun = 1, passThreshold = 1 }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Delete, $"{url}/{questions[0].GetProperty("id").GetGuid()}", Ben, null, HttpStatusCode.NoContent); // taken out, not deleted
        (await SendAsync(api, HttpMethod.Get, url, Ben, expected: HttpStatusCode.OK)).EnumerateArray().Count(q => q.GetProperty("isActive").GetBoolean()).ShouldBe(1);
    }

    [Fact]
    public async Task The_team_searches_people_to_assign_by_name_or_personnel_number_and_others_cannot()
    {
        var api = await StartedAsync();

        var found = await SendAsync(api, HttpMethod.Get, "/api/trainings/people?query=mus", Ben, expected: HttpStatusCode.OK);
        found.EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldBe(["Erika Mustermann"]);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/people?query=m", Ben, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0); // too short
        await SendAsync(api, HttpMethod.Get, "/api/trainings/people?query=mus", Erika, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/trainings/people?query=mus", null, null, HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------ the PDF

    [Fact]
    public async Task Only_a_real_pdf_is_accepted_and_only_assigned_people_and_the_team_can_open_it()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben);

        using (var png = await api.UploadFileAsync($"/api/trainings/{course}/document", Ben, Png, "Belehrung.pdf")) // a picture with a PDF name
        {
            png.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var text = await api.UploadFileAsync($"/api/trainings/{course}/document", Ben, Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>"), "x.pdf"))
        {
            text.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var empty = await api.UploadFileAsync($"/api/trainings/{course}/document", Ben, [], "x.pdf"))
        {
            empty.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var foreign = await api.UploadFileAsync($"/api/trainings/{course}/document", Revisor, Pdf, "x.pdf"))
        {
            foreign.StatusCode.ShouldBe(HttpStatusCode.Forbidden); // another role
        }

        await UploadPdfAsync(api, course, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);

        using (var assigned = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/document", Erika))
        {
            assigned.StatusCode.ShouldBe(HttpStatusCode.OK);
            assigned.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
            assigned.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
            assigned.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("sandbox");
            (await assigned.Content.ReadAsByteArrayAsync()).ShouldBe(Pdf);
        }

        foreach (var (person, status) in new[] { (Ben, HttpStatusCode.OK), (Hanna, HttpStatusCode.OK), (Revisor, HttpStatusCode.NotFound), (It, HttpStatusCode.OK) })
        {
            using var response = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/document", person);
            response.StatusCode.ShouldBe(status);
        }

        using (var nobody = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/document", Guid.Parse("00000000-0000-0000-0000-0000000000ee")))
        {
            nobody.StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized, HttpStatusCode.NotFound);
        }

        await SendAsync(api, HttpMethod.Delete, $"/api/trainings/{course}/document", Ben, null, HttpStatusCode.NoContent);
        using var gone = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/document", Erika);
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ the way of a person

    [Fact]
    public async Task A_person_reads_the_document_first_then_takes_the_quiz_and_passes()
    {
        var api = await StartedAsync();
        var (course, assignment) = await AssignedAsync(api);

        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("step").GetString().ShouldBe("read");
        mine.GetProperty("needsReading").GetBoolean().ShouldBeTrue();
        mine.GetProperty("name").GetString().ShouldBe("Gesundheitsbelehrung");
        mine.GetProperty("dueOn").GetString().ShouldBe("2026-11-06"); // 14 days
        (await NotificationsAsync(api, "portal.training-assigned.employee")).Single().RecipientEmployeeIds.ShouldBe([Erika]);
        (await NotificationsAsync(api, "portal.training-assigned.employee")).Single().Data.ShouldBeEmpty(); // no data, not even the name

        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Conflict); // not read yet
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("step").GetString().ShouldBe("quiz");

        var run = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
        run.GetProperty("asked").GetInt32().ShouldBe(2);
        run.GetProperty("questions").GetArrayLength().ShouldBe(2);
        run.GetProperty("questions").EnumerateArray().SelectMany(q => q.GetProperty("options").EnumerateArray()).ShouldAllBe(o => o.GetProperty("correct").ValueKind == JsonValueKind.Null); // no solution yet
        run.GetProperty("questions").EnumerateArray().ShouldAllBe(q => q.GetProperty("grade").ValueKind == JsonValueKind.Null);

        var resumed = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.OK); // an open run is continued, not drawn again
        resumed.GetProperty("id").GetGuid().ShouldBe(run.GetProperty("id").GetGuid());

        var done = await TakeAsync(api, course, run, right: true);
        done.GetProperty("passed").GetBoolean().ShouldBeTrue();
        done.GetProperty("correct").GetInt32().ShouldBe(2);
        done.GetProperty("questions").EnumerateArray().ShouldAllBe(q => q.GetProperty("grade").GetString() == "correct");
        done.GetProperty("questions").EnumerateArray().SelectMany(q => q.GetProperty("options").EnumerateArray()).ShouldContain(o => o.GetProperty("correct").GetBoolean()); // now the solution is shown

        var after = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        after.GetProperty("state").GetString().ShouldBe("done");
        after.GetProperty("lastPassed").GetBoolean().ShouldBeTrue();
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Conflict); // done
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/runs/{run.GetProperty("id").GetGuid()}/submit", Erika, null, HttpStatusCode.Conflict); // submitted already
    }

    [Fact]
    public async Task A_failed_quiz_gets_a_new_deadline_and_can_be_repeated_with_a_new_draw()
    {
        var api = await StartedAsync();
        var (course, assignment) = await AssignedAsync(api, questions: 6);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        api.Services.GetRequiredService<FakeTimeProvider>().SetUtcNow(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));

        var first = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
        var failed = await TakeAsync(api, course, first, right: false);
        failed.GetProperty("passed").GetBoolean().ShouldBeFalse();
        failed.GetProperty("correct").GetInt32().ShouldBe(0);

        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("state").GetString().ShouldBe("open");
        mine.GetProperty("dueOn").GetString().ShouldBe("2026-11-17"); // 14 days from the failure
        mine.GetProperty("lastPassed").GetBoolean().ShouldBeFalse();

        var second = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
        var firstIds = first.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("id").GetGuid()).ToHashSet();
        second.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("id").GetGuid()).ShouldAllBe(id => !firstIds.Contains(id)); // 6 questions, 2 asked: the last ones are out
        (await TakeAsync(api, course, second, right: true)).GetProperty("passed").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_training_without_questions_is_done_when_the_document_is_confirmed_as_read()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben);
        await UploadPdfAsync(api, course, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);
        var assignment = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("assignmentId").GetGuid();

        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Conflict); // there is no quiz
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);

        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("state").GetString().ShouldBe("done");
        mine.GetProperty("step").GetString().ShouldBe("done");
    }

    [Fact]
    public async Task A_quiz_without_a_document_starts_at_once_and_reading_is_not_possible()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben);
        await AddQuestionsAsync(api, course, Ben, 2);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { questionsPerRun = 2, passThreshold = 1 }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);
        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        var assignment = mine.GetProperty("assignmentId").GetGuid();
        mine.GetProperty("step").GetString().ShouldBe("quiz");

        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_new_document_has_to_be_read_again_by_those_who_have_not_finished()
    {
        var api = await StartedAsync();
        var (course, assignment) = await AssignedAsync(api);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);

        await UploadPdfAsync(api, course, Ben); // replaced

        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("needsReading").GetBoolean().ShouldBeTrue();
        mine.GetProperty("step").GetString().ShouldBe("read");
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Nobody_sees_the_run_or_the_assignment_of_somebody_else()
    {
        var api = await StartedAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.TrainingTake));
        var (_, assignment) = await AssignedAsync(api);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        var run = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
        var runId = run.GetProperty("id").GetGuid();

        await SendAsync(api, HttpMethod.Get, $"/api/trainings/runs/{runId}", Revisor, expected: HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/runs/{runId}", Revisor, new { answers = Array.Empty<object>() }, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/runs/{runId}/submit", Revisor, null, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Revisor, null, HttpStatusCode.NotFound);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Revisor, null, HttpStatusCode.NotFound);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Revisor, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0);
        await SendAsync(api, HttpMethod.Get, "/api/trainings/me", null, null, HttpStatusCode.Unauthorized);
        await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Guid.Parse("00000000-0000-0000-0000-0000000000ef"), null, HttpStatusCode.Forbidden); // may not take trainings
    }

    [Fact]
    public async Task Answers_must_belong_to_the_run_and_single_choice_takes_one()
    {
        var api = await StartedAsync();
        var (_, assignment) = await AssignedAsync(api, questions: 2);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        var run = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
        var runId = run.GetProperty("id").GetGuid();
        var single = run.GetProperty("questions").EnumerateArray().First(q => q.GetProperty("kind").GetString() == "singlechoice");
        var options = single.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetGuid()).ToList();

        await SendAsync(api, HttpMethod.Put, $"/api/trainings/runs/{runId}", Erika, new { answers = new[] { new { questionId = Guid.NewGuid(), optionIds = options } } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/runs/{runId}", Erika, new { answers = new[] { new { questionId = single.GetProperty("id").GetGuid(), optionIds = new[] { Guid.NewGuid() } } } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/runs/{runId}", Erika, new { answers = new[] { new { questionId = single.GetProperty("id").GetGuid(), optionIds = options.Take(2).ToList() } } }, HttpStatusCode.UnprocessableEntity);
        var saved = await SendAsync(api, HttpMethod.Put, $"/api/trainings/runs/{runId}", Erika, new { answers = new[] { new { questionId = single.GetProperty("id").GetGuid(), optionIds = options.Take(1).ToList() } } }, HttpStatusCode.OK);
        saved.GetProperty("questions").EnumerateArray().First(q => q.GetProperty("id").GetGuid() == single.GetProperty("id").GetGuid()).GetProperty("options").EnumerateArray().Count(o => o.GetProperty("selected").GetBoolean()).ShouldBe(1);
    }

    // ------------------------------------------------------------------ assigning and the proof

    [Fact]
    public async Task Assigning_skips_people_who_have_it_open_or_have_left_and_needs_content_and_the_right_role()
    {
        var api = await StartedAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == It)).ExitDate = new DateOnly(2026, 10, 1); // has left
            await db.SaveChangesAsync();
        }

        var empty = await CreateCourseAsync(api, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{empty}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.Conflict); // no document, no questions
        await UploadPdfAsync(api, empty, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{empty}/assign", Revisor, new { employeeIds = new[] { Erika } }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{empty}/assign", Ben, new { employeeIds = Array.Empty<Guid>() }, HttpStatusCode.UnprocessableEntity);

        var result = await SendAsync(api, HttpMethod.Post, $"/api/trainings/{empty}/assign", Ben, new { employeeIds = new[] { Erika, It, Guid.NewGuid() } }, HttpStatusCode.OK);
        result.GetProperty("created").GetInt32().ShouldBe(1); // Ingo has left, the third is unknown
        result.GetProperty("skipped").GetInt32().ShouldBe(2);
        var again = await SendAsync(api, HttpMethod.Post, $"/api/trainings/{empty}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);
        again.GetProperty("created").GetInt32().ShouldBe(0); // open already
        (await NotificationsAsync(api, "portal.training-assigned.employee")).Count.ShouldBe(1);

        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{empty}", Ben, new { isActive = false }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{empty}/assign", Ben, new { employeeIds = new[] { Ben } }, HttpStatusCode.Conflict); // not active
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).GetArrayLength().ShouldBe(0); // an open one of a training taken out of use is not shown
    }

    [Fact]
    public async Task A_whole_store_can_be_assigned_to_a_training()
    {
        var api = await StartedAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            foreach (var person in await db.People.Where(p => p.EmployeeId == It || p.EmployeeId == Revisor).ToListAsync())
            {
                person.HomeStoreId = StoreA; // the role events of the set-up carry no main store
            }

            await db.SaveChangesAsync();
        }

        var course = await CreateCourseAsync(api, Ben);
        await UploadPdfAsync(api, course, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);

        var stores = await SendAsync(api, HttpMethod.Get, "/api/trainings/stores", Ben, expected: HttpStatusCode.OK);
        stores.EnumerateArray().Single(s => s.GetProperty("storeId").GetGuid() == StoreA).GetProperty("people").GetInt32().ShouldBe(4);
        stores.EnumerateArray().Select(s => s.GetProperty("storeId").GetGuid()).ShouldNotContain(StoreD); // closed

        var result = await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { storeIds = new[] { StoreA } }, HttpStatusCode.OK);
        result.GetProperty("created").GetInt32().ShouldBe(3);
        result.GetProperty("skipped").GetInt32().ShouldBe(1);

        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { storeIds = new[] { Guid.NewGuid() } }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { storeIds = new[] { StoreC } }, HttpStatusCode.UnprocessableEntity); // nobody there
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Revisor, new { storeIds = new[] { StoreA } }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/trainings/stores", Erika, expected: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_team_sees_who_did_the_training_and_gets_the_proof_as_a_file()
    {
        var api = await StartedAsync();
        var (course, assignment) = await AssignedAsync(api);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { It } }, HttpStatusCode.OK);

        var before = (await SendAsync(api, HttpMethod.Get, $"/api/trainings/{course}/participants", It, expected: HttpStatusCode.OK)).EnumerateArray().ToList();
        before.Select(p => p.GetProperty("name").GetString()).ShouldBe(["Erika Mustermann", "Ingo IT"]);
        before.ShouldAllBe(p => p.GetProperty("state").GetString() == "open");

        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        var run = await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);
        await TakeAsync(api, course, run, right: true);

        var after = (await SendAsync(api, HttpMethod.Get, $"/api/trainings/{course}/participants", Ben, expected: HttpStatusCode.OK)).EnumerateArray().ToList();
        var erika = after.Single(p => p.GetProperty("name").GetString() == "Erika Mustermann");
        erika.GetProperty("state").GetString().ShouldBe("done");
        erika.GetProperty("lastCorrect").GetInt32().ShouldBe(2);
        after.Single(p => p.GetProperty("name").GetString() == "Ingo IT").GetProperty("state").GetString().ShouldBe("open");

        var list = (await SendAsync(api, HttpMethod.Get, "/api/trainings/manage", Ben, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("participants");
        list.GetProperty("assigned").GetInt32().ShouldBe(2);
        list.GetProperty("done").GetInt32().ShouldBe(1);
        list.GetProperty("open").GetInt32().ShouldBe(1);

        using var csv = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/participants.csv", Ben);
        csv.StatusCode.ShouldBe(HttpStatusCode.OK);
        csv.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        bytes.Take(3).ToArray().ShouldBe([0xEF, 0xBB, 0xBF]); // opens in Excel with the right characters
        var text = Encoding.UTF8.GetString(bytes);
        text.ShouldContain("Name;Personalnummer;Zugewiesen am;Fällig am;Stand;Gelesen am;Unterschrieben am;Erledigt am;Ergebnis");
        text.ShouldContain("Erika Mustermann;");
        text.ShouldContain(";erledigt;");
        text.ShouldContain(";2/2");

        using var forbidden = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/participants.csv", Revisor);
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // ------------------------------------------------------------------ automatic assignment and reminders

    [Fact]
    public async Task New_people_get_the_training_at_their_entry_and_it_comes_again_after_the_interval_but_only_when_the_quiz_is_set_up_to_assign()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben, Course(refresh: 6));
        await UploadPdfAsync(api, course, Ben);
        var fresh = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
        var old = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.People.AddRange(
                new PersonRecord { EmployeeId = fresh, Name = "Neu Dabei", EntryDate = new DateOnly(2026, 10, 23) },
                new PersonRecord { EmployeeId = old, Name = "Schon Lange", EntryDate = new DateOnly(2020, 1, 1) });
            await db.SaveChangesAsync();
        }

        async Task<int> RoundAsync()
        {
            using var scope = api.Services.CreateScope();
            var created = await scope.ServiceProvider.GetRequiredService<TrainingService>().RunAutomaticAsync(CancellationToken.None);
            return created.Count;
        }

        (await RoundAsync()).ShouldBe(0); // everything automatic is off until the start date of the quiz is set (the go-live must not assign it to everybody)

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.QuizSettings.Add(new QuizSettingsRecord { AssignFrom = new DateOnly(2026, 10, 1) });
            await db.SaveChangesAsync();
        }

        (await RoundAsync()).ShouldBe(1); // only the one who entered after the start date
        (await RoundAsync()).ShouldBe(0); // not twice
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            var assignment = await db.TrainingAssignments.SingleAsync();
            assignment.EmployeeId.ShouldBe(fresh);
            assignment.Reason.ShouldBe(QuizAssignmentReason.Initial);
            assignment.DueOn.ShouldBe(new DateOnly(2026, 11, 6));
            assignment.State = QuizAssignmentState.Passed;
            assignment.CompletedAt = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero); // passed more than six months ago
            await db.SaveChangesAsync();
        }

        (await RoundAsync()).ShouldBe(1);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.TrainingAssignments.CountAsync(a => a.Reason == QuizAssignmentReason.Refresh && a.EmployeeId == fresh)).ShouldBe(1);
        }
    }

    [Fact]
    public async Task A_training_that_is_not_for_new_people_is_not_assigned_at_entry_and_one_without_content_never()
    {
        var api = await StartedAsync();
        var manual = await CreateCourseAsync(api, Ben, Course(name: "Nur von Hand", onHire: false));
        await UploadPdfAsync(api, manual, Ben);
        await CreateCourseAsync(api, Ben, Course(name: "Leer")); // no document, no questions
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.People.Add(new PersonRecord { EmployeeId = Guid.NewGuid(), Name = "Neu Dabei", EntryDate = new DateOnly(2026, 10, 23) });
            db.QuizSettings.Add(new QuizSettingsRecord { AssignFrom = new DateOnly(2026, 10, 1) });
            await db.SaveChangesAsync();
        }

        using var round = api.Services.CreateScope();
        (await round.ServiceProvider.GetRequiredService<TrainingService>().RunAutomaticAsync(CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Reminders_go_out_once_per_step_without_content_and_not_to_people_who_have_left()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben, Course(dueDays: 7));
        await UploadPdfAsync(api, course, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);

        async Task<int> RoundAsync()
        {
            using var scope = api.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<TrainingService>().RunRemindersAsync(CancellationToken.None);
        }

        (await RoundAsync()).ShouldBe(1); // due in 7 days: the first reminder is today
        (await RoundAsync()).ShouldBe(0); // not twice
        var sent = (await NotificationsAsync(api, "portal.training-reminder.employee")).Single();
        sent.RecipientEmployeeIds.ShouldBe([Erika]);
        sent.Data.ShouldBeEmpty();

        var clock = api.Services.GetRequiredService<FakeTimeProvider>();
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 30, 6, 0, 0, TimeSpan.Zero)); // the due day, but before 08:00
        (await RoundAsync()).ShouldBe(0);
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 30, 9, 0, 0, TimeSpan.Zero));
        (await RoundAsync()).ShouldBe(1); // on the due day

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            (await db.People.SingleAsync(p => p.EmployeeId == Erika)).ExitDate = new DateOnly(2026, 10, 25); // has left
            await db.SaveChangesAsync();
        }

        clock.SetUtcNow(new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero)); // +3 days
        (await RoundAsync()).ShouldBe(0);
    }

    private const string SignaturePng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    [Fact]
    public async Task A_signature_can_be_switched_on_when_the_training_is_created_and_only_matters_with_a_document()
    {
        var api = await StartedAsync();
        var created = await SendAsync(api, HttpMethod.Post, "/api/trainings", Ben, new { name = "Brandschutz", ownerRole = "Personalabteilung", requiresSignature = true }, HttpStatusCode.Created);
        created.GetProperty("requiresSignature").GetBoolean().ShouldBeTrue();
        var course = created.GetProperty("id").GetGuid();

        await UploadPdfAsync(api, course, Ben);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);
        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("requiresSignature").GetBoolean().ShouldBeTrue();

        (await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { requiresSignature = false }, HttpStatusCode.OK)).GetProperty("requiresSignature").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Switching_the_signature_on_later_asks_those_who_have_not_finished_to_confirm_again_with_a_signature()
    {
        var api = await StartedAsync();
        var (course, assignment) = await AssignedAsync(api); // document and quiz, no signature yet
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("step").GetString().ShouldBe("quiz");

        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { requiresSignature = true }, HttpStatusCode.OK);

        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("step").GetString().ShouldBe("read");
        mine.GetProperty("needsReading").GetBoolean().ShouldBeTrue();
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, new { signature = SignaturePng }, HttpStatusCode.NoContent);

        // saving again without a change does not ask anybody again
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { requiresSignature = true }, HttpStatusCode.OK);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("step").GetString().ShouldBe("quiz");
    }

    [Fact]
    public async Task Confirming_the_reading_needs_a_drawn_png_signature_which_only_the_team_sees_and_the_erasure_removes()
    {
        var api = await StartedAsync();
        var course = await CreateCourseAsync(api, Ben);
        await UploadPdfAsync(api, course, Ben);
        await SendAsync(api, HttpMethod.Put, $"/api/trainings/{course}", Ben, new { requiresSignature = true }, HttpStatusCode.OK);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/{course}/assign", Ben, new { employeeIds = new[] { Erika } }, HttpStatusCode.OK);
        var mine = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        mine.GetProperty("requiresSignature").GetBoolean().ShouldBeTrue();
        var assignment = mine.GetProperty("assignmentId").GetGuid();
        var read = $"/api/trainings/assignments/{assignment}/read";

        await SendAsync(api, HttpMethod.Post, read, Erika, null, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, read, Erika, new { signature = "" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, read, Erika, new { signature = "das ist kein Bild" }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, read, Erika, new { signature = Convert.ToBase64String(Encoding.ASCII.GetBytes("GIF89a not a png")) }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, read, Erika, new { signature = Convert.ToBase64String(new byte[400 * 1024]) }, HttpStatusCode.UnprocessableEntity);
        (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single().GetProperty("step").GetString().ShouldBe("read");

        await SendAsync(api, HttpMethod.Post, read, Erika, new { signature = "data:image/png;base64," + SignaturePng }, HttpStatusCode.NoContent);
        var done = (await SendAsync(api, HttpMethod.Get, "/api/trainings/me", Erika, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        done.GetProperty("state").GetString().ShouldBe("done");

        var participant = (await SendAsync(api, HttpMethod.Get, $"/api/trainings/{course}/participants", Ben, expected: HttpStatusCode.OK)).EnumerateArray().Single();
        participant.GetProperty("signedAt").ValueKind.ShouldBe(JsonValueKind.String);
        var url = $"/api/trainings/{course}/participants/{assignment}/signature";
        using (var image = await api.SendAsync(HttpMethod.Get, url, Ben))
        {
            image.StatusCode.ShouldBe(HttpStatusCode.OK);
            image.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
            (await image.Content.ReadAsByteArrayAsync()).ShouldBe(Convert.FromBase64String(SignaturePng));
        }

        // not the person herself, not a team of another role
        await SendAsync(api, HttpMethod.Get, url, Erika, null, HttpStatusCode.Forbidden);
        using (var other = await api.SendAsync(HttpMethod.Get, url, Revisor))
        {
            ((int)other.StatusCode).ShouldBeInRange(403, 404);
        }

        using (var csv = await api.SendAsync(HttpMethod.Get, $"/api/trainings/{course}/participants.csv", Ben))
        {
            (await csv.Content.ReadAsStringAsync()).ShouldContain("Unterschrieben am");
        }

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));
        using var scope = api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().TrainingSignatures.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_training_without_a_required_signature_ignores_one_and_stores_nothing()
    {
        var api = await StartedAsync();
        var (_, assignment) = await AssignedAsync(api);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, new { signature = SignaturePng }, HttpStatusCode.NoContent);
        using var scope = api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().TrainingSignatures.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Data_erasure_removes_assignments_and_runs_of_the_person_but_not_the_training()
    {
        var api = await StartedAsync();
        var (course, assignment) = await AssignedAsync(api);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/read", Erika, null, HttpStatusCode.NoContent);
        await SendAsync(api, HttpMethod.Post, $"/api/trainings/assignments/{assignment}/runs", Erika, null, HttpStatusCode.Created);

        await api.DeliverAsync(new BcIntegration.Contracts.EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Erika));

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        (await db.TrainingAssignments.CountAsync()).ShouldBe(0);
        (await db.TrainingRuns.CountAsync()).ShouldBe(0);
        (await db.TrainingCourses.CountAsync(c => c.Id == course)).ShouldBe(1);
    }
}
