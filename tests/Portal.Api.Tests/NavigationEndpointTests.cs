using System.Net;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>Areas of the portal that are hidden for everybody (for example the working time account until its content is ready).</summary>
public sealed class NavigationEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static async Task<List<string>> HiddenAsync(PortalApi api, Guid? person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/navigation/hidden", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return [.. (await DataAsync(response)).EnumerateArray().Select(e => e.GetString()!)];
    }

    [Fact]
    public async Task Nothing_is_hidden_at_first_and_everybody_who_is_signed_in_can_read_the_list()
    {
        await using var api = await StartAsync(postgres);

        (await HiddenAsync(api, Erika)).ShouldBeEmpty();
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/navigation/hidden", null);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_administration_hides_and_shows_areas_and_the_list_is_replaced()
    {
        await using var api = await StartAsync(postgres);

        using var hide = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", Hanna, new { paths = new List<string> { "working-time", "faq", "working-time" } });
        hide.StatusCode.ShouldBe(HttpStatusCode.OK, await hide.Content.ReadAsStringAsync());
        (await HiddenAsync(api, Erika)).ShouldBe(["faq", "working-time"]);

        using var show = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", Hanna, new { paths = new List<string> { "faq" } });
        show.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await HiddenAsync(api, Erika)).ShouldBe(["faq"]);

        using var empty = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", Hanna, new { paths = new List<string>() });
        empty.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await HiddenAsync(api, Erika)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_with_the_right_and_with_sensible_paths()
    {
        await using var api = await StartAsync(postgres);

        using var noRight = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", Erika, new { paths = new List<string> { "working-time" } });
        using var anonymous = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", null, new { paths = new List<string> { "working-time" } });
        using var broken = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", Hanna, new { paths = new List<string> { "../etc" } });
        using var itself = await api.SendAsync(HttpMethod.Put, "/api/navigation/hidden", Hanna, new { paths = new List<string> { "admin/navigation" } });

        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        broken.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        itself.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await HiddenAsync(api, Erika)).ShouldBeEmpty();
    }
}
