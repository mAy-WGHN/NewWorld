using System.Net;
using System.Text.Json;
using BcIntegration.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portal.Core;
using Portal.Core.StoreChecks;
using Portal.Infrastructure;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The Filialcheck (decision 70). Ben audits store A (<c>storecheck:submit</c>), Rita reads store A (<c>storecheck:read</c>), Erika has nothing.
/// The clock is Friday 2026-10-23.
/// </summary>
public sealed class StoreCheckEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Day = "2026-10-23";

    private async Task<PortalApi> StartedAsync()
    {
        var api = await StartAsync(postgres);
        api.Grant(Ben, new TestGrant(PortalPrivileges.StoreCheckSubmit, [StoreA]));
        api.Grant(Revisor, new TestGrant(PortalPrivileges.StoreCheckRead, [StoreA]));
        return api;
    }

    private static async Task<JsonElement> SendAsync(PortalApi api, HttpMethod method, string url, Guid? person, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await api.SendAsync(method, url, person, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return response.StatusCode is HttpStatusCode.NoContent || !response.IsSuccessStatusCode ? default : await DataAsync(response);
    }

    private static async Task<Guid> CreateAsync(PortalApi api, string type = "vaping") =>
        (await SendAsync(api, HttpMethod.Post, "/api/store-checks", Ben, new { storeId = StoreA, type, visitDate = Day }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static object Update(int version, object? content = null, string type = "vaping", string visitDate = Day) =>
        new { version, type, visitDate, content = content ?? new { answers = new Dictionary<string, string> { ["exterior.1"] = "bad", ["team.1"] = "ok" }, contact = "Erika" } };

    private static async Task<HttpResponseMessage> PhotoAsync(PortalApi api, Guid check, Guid person, string itemKey, byte[]? content = null) =>
        await api.UploadFileAsync($"/api/store-checks/{check}/photos?itemKey={itemKey}", person, content ?? Png, "foto.png");

    [Fact]
    public async Task The_form_offers_the_points_and_only_the_stores_of_the_reach()
    {
        var api = await StartedAsync();

        var form = await SendAsync(api, HttpMethod.Get, "/api/store-checks/form", Ben);

        form.GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ShouldBe([StoreA]);
        form.GetProperty("sections").GetArrayLength().ShouldBe(9);
        form.GetProperty("figures").GetArrayLength().ShouldBe(6);
    }

    [Fact]
    public async Task Without_a_right_there_is_no_form_no_list_and_no_check()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Get, "/api/store-checks/form", Erika, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/store-checks", Erika, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/store-checks", Erika, new { storeId = StoreA, type = "vaping", visitDate = Day }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/store-checks/form", null, expected: HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_check_needs_a_store_in_reach_a_type_and_a_visit_that_has_happened()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Post, "/api/store-checks", Ben, new { storeId = StoreB, type = "vaping", visitDate = Day }, HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Post, "/api/store-checks", Ben, new { storeId = StoreA, type = "other", visitDate = Day }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Post, "/api/store-checks", Ben, new { storeId = StoreA, type = "kiosk", visitDate = "2026-10-24" }, HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task The_auditor_saves_a_draft_and_completes_it_and_the_reader_sees_it_only_then()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api);

        var saved = await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{id}", Ben, Update(1));
        saved.GetProperty("version").GetInt32().ShouldBe(2);
        saved.GetProperty("content").GetProperty("answers").GetProperty("exterior.1").GetString().ShouldBe("bad");

        await SendAsync(api, HttpMethod.Get, $"/api/store-checks/{id}", Revisor, expected: HttpStatusCode.NotFound);
        (await SendAsync(api, HttpMethod.Get, "/api/store-checks", Revisor)).GetArrayLength().ShouldBe(0);

        var done = await SendAsync(api, HttpMethod.Post, $"/api/store-checks/{id}/complete", Ben, new { version = 2 });
        done.GetProperty("status").GetString().ShouldBe("completed");

        var seen = await SendAsync(api, HttpMethod.Get, $"/api/store-checks/{id}", Revisor);
        seen.GetProperty("auditor").GetString().ShouldBe("Ben Beispiel");
        seen.GetProperty("canEdit").GetBoolean().ShouldBeFalse();
        var row = (await SendAsync(api, HttpMethod.Get, "/api/store-checks", Revisor))[0];
        row.GetProperty("bad").GetInt32().ShouldBe(1);
        row.GetProperty("ok").GetInt32().ShouldBe(1);
        row.GetProperty("total").GetInt32().ShouldBe(51);

        // completed is final
        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{id}", Ben, Update(3), HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Delete, $"/api/store-checks/{id}", Ben, expected: HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task An_outdated_version_and_unknown_points_are_refused()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api);
        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{id}", Ben, Update(1));

        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{id}", Ben, Update(1), HttpStatusCode.Conflict);
        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{id}", Ben, Update(2, new { answers = new Dictionary<string, string> { ["x.1"] = "ok" } }), HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Photos_are_taken_for_marked_points_at_most_three_and_seen_with_the_check()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api);

        var photos = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            using var ok = await PhotoAsync(api, id, Ben, "exterior.1");
            ok.StatusCode.ShouldBe(HttpStatusCode.Created, await ok.Content.ReadAsStringAsync());
            photos.Add((await DataAsync(ok)).GetProperty("id").GetGuid());
        }

        using (var fourth = await PhotoAsync(api, id, Ben, "exterior.1"))
        {
            fourth.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var noPhotoPoint = await PhotoAsync(api, id, Ben, "service.1"))
        {
            noPhotoPoint.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var noImage = await PhotoAsync(api, id, Ben, "exterior.2", [1, 2, 3]))
        {
            noImage.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var foreign = await PhotoAsync(api, id, Revisor, "exterior.2"))
        {
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using (var hidden = await api.SendAsync(HttpMethod.Get, $"/api/store-checks/{id}/photos/{photos[0]}", Revisor))
        {
            hidden.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        await SendAsync(api, HttpMethod.Delete, $"/api/store-checks/{id}/photos/{photos[2]}", Ben, expected: HttpStatusCode.NoContent);
        await SendAsync(api, HttpMethod.Post, $"/api/store-checks/{id}/complete", Ben, new { version = 1 });

        using var seen = await api.SendAsync(HttpMethod.Get, $"/api/store-checks/{id}/photos/{photos[0]}", Revisor);
        seen.StatusCode.ShouldBe(HttpStatusCode.OK);
        seen.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        Directory.GetFiles(api.StoreCheckFolder).Length.ShouldBe(2);
    }

    [Fact]
    public async Task A_completed_check_of_another_store_is_forbidden_and_a_draft_can_be_deleted_with_its_photos()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api);
        using (var photo = await PhotoAsync(api, id, Ben, "section:service"))
        {
            photo.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        await SendAsync(api, HttpMethod.Delete, $"/api/store-checks/{id}", Ben, expected: HttpStatusCode.NoContent);
        Directory.GetFiles(api.StoreCheckFolder).ShouldBeEmpty();

        var other = await CreateAsync(api);
        await SendAsync(api, HttpMethod.Post, $"/api/store-checks/{other}/complete", Ben, new { version = 1 });
        api.Grant(Revisor, new TestGrant(PortalPrivileges.StoreCheckRead, [StoreB]));
        await SendAsync(api, HttpMethod.Get, $"/api/store-checks/{other}", Revisor, expected: HttpStatusCode.Forbidden);
    }

    private static object Template(int version, params object[] extraSections)
    {
        var sections = StoreCheckCatalog.Sections.Select(s => (object)new
        {
            key = s.Key,
            title = s.Title,
            scope = s.Scope.ToString(),
            hint = s.Hint,
            items = s.Items.Select(i => new { key = i.Key, text = i.Key == "exterior.1" ? "Neu formuliert" : i.Text, photo = i.Photo }),
        });
        return new { version, sections = sections.Concat(extraSections).ToArray() };
    }

    private static object NewSection() => new { title = "Zusatz", scope = "All", items = new[] { new { text = "Neuer Punkt", photo = false } } };

    [Fact]
    public async Task Only_the_template_right_reads_and_changes_the_points()
    {
        var api = await StartedAsync();

        await SendAsync(api, HttpMethod.Get, "/api/store-checks/template", Ben, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Put, "/api/store-checks/template", Ben, Template(0), HttpStatusCode.Forbidden);

        api.Grant(Erika, new TestGrant(PortalPrivileges.StoreCheckManageTemplate));
        var template = await SendAsync(api, HttpMethod.Get, "/api/store-checks/template", Erika);
        template.GetProperty("version").GetInt32().ShouldBe(0);
        template.GetProperty("sections").GetArrayLength().ShouldBe(9);
    }

    [Fact]
    public async Task A_change_of_the_points_counts_for_new_checks_only()
    {
        var api = await StartedAsync();
        api.Grant(Erika, new TestGrant(PortalPrivileges.StoreCheckManageTemplate));
        var old = await CreateAsync(api);

        var saved = await SendAsync(api, HttpMethod.Put, "/api/store-checks/template", Erika, Template(0, NewSection()));
        saved.GetProperty("version").GetInt32().ShouldBe(1);
        var added = saved.GetProperty("sections")[9].GetProperty("items")[0].GetProperty("key").GetString()!;

        var fresh = await CreateAsync(api);
        var freshCheck = await SendAsync(api, HttpMethod.Get, $"/api/store-checks/{fresh}", Ben);
        freshCheck.GetProperty("sections").GetArrayLength().ShouldBe(10);
        freshCheck.GetProperty("sections")[0].GetProperty("items")[0].GetProperty("text").GetString().ShouldBe("Neu formuliert");
        var oldCheck = await SendAsync(api, HttpMethod.Get, $"/api/store-checks/{old}", Ben);
        oldCheck.GetProperty("sections").GetArrayLength().ShouldBe(9);

        var answer = new { answers = new Dictionary<string, string> { [added] = "ok" } };
        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{fresh}", Ben, Update(1, answer));
        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{old}", Ben, Update(1, answer), HttpStatusCode.UnprocessableEntity);
        (await SendAsync(api, HttpMethod.Get, "/api/store-checks/form", Ben)).GetProperty("sections").GetArrayLength().ShouldBe(10);
    }

    [Fact]
    public async Task An_outdated_or_broken_template_is_refused()
    {
        var api = await StartedAsync();
        api.Grant(Erika, new TestGrant(PortalPrivileges.StoreCheckManageTemplate));

        await SendAsync(api, HttpMethod.Put, "/api/store-checks/template", Erika, new { version = 0, sections = Array.Empty<object>() }, HttpStatusCode.UnprocessableEntity);
        await SendAsync(api, HttpMethod.Put, "/api/store-checks/template", Erika, Template(0));
        await SendAsync(api, HttpMethod.Put, "/api/store-checks/template", Erika, Template(0), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task The_statistics_count_completed_checks_of_the_stores_in_reach()
    {
        var api = await StartedAsync();
        var done = await CreateAsync(api);
        await SendAsync(api, HttpMethod.Put, $"/api/store-checks/{done}", Ben, Update(1));
        await SendAsync(api, HttpMethod.Post, $"/api/store-checks/{done}/complete", Ben, new { version = 2 });
        await CreateAsync(api); // a draft does not count

        await SendAsync(api, HttpMethod.Get, "/api/store-checks/statistics", Ben, expected: HttpStatusCode.Forbidden);
        api.Grant(Erika, new TestGrant(PortalPrivileges.StoreCheckReadStatistics, [StoreA]));

        var statistics = await SendAsync(api, HttpMethod.Get, "/api/store-checks/statistics", Erika);
        statistics.GetProperty("checks").GetInt32().ShouldBe(1);
        statistics.GetProperty("percent").GetInt32().ShouldBe(50);
        var store = statistics.GetProperty("stores").EnumerateArray().Single();
        store.GetProperty("storeId").GetGuid().ShouldBe(StoreA);
        store.GetProperty("lastVisit").GetString().ShouldBe(Day);
        statistics.GetProperty("points")[0].GetProperty("key").GetString().ShouldBe("exterior.1");
        var finding = store.GetProperty("findings").EnumerateArray().Single();
        finding.GetProperty("visitDate").GetString().ShouldBe(Day);
        finding.GetProperty("text").GetString().ShouldBe("Filiale von außen gut erkennbar");
        statistics.GetRawText().ShouldNotContain("Erika");

        await SendAsync(api, HttpMethod.Get, $"/api/store-checks/statistics?storeId={StoreB}", Erika, expected: HttpStatusCode.Forbidden);
        await SendAsync(api, HttpMethod.Get, "/api/store-checks/statistics?from=2026-10-24&to=2026-10-23", Erika, expected: HttpStatusCode.UnprocessableEntity);
        (await SendAsync(api, HttpMethod.Get, "/api/store-checks/statistics?from=2025-01-01&to=2025-12-31", Erika)).GetProperty("checks").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task After_an_erasure_the_check_stays_but_no_longer_names_the_auditor()
    {
        var api = await StartedAsync();
        var id = await CreateAsync(api);

        await api.DeliverAsync(new EmployeeDataErasureRequested(Guid.NewGuid(), Guid.NewGuid(), Start, Ben));

        using var scope = api.Services.CreateScope();
        var check = await scope.ServiceProvider.GetRequiredService<PortalDbContext>().StoreChecks.AsNoTracking().SingleAsync(c => c.Id == id);
        check.AuditorId.ShouldBe(Guid.Empty);
    }
}
