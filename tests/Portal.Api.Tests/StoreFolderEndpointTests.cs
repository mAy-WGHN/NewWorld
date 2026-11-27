using System.Net;
using Portal.Core;
using Portal.Core.StoreFolders;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>
/// The links to the OneDrive folders of the stores: everybody sees the folder of their own main store, leaders (district, region) all, the privilege adds stores
/// or all. The folder itself is protected by its share setting in OneDrive, not by the portal.
/// </summary>
public sealed class StoreFolderEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid District = Guid.Parse("00000000-0000-0000-0000-0000000d1800");
    private static readonly Guid Region = Guid.Parse("00000000-0000-0000-0000-0000000e1800");

    private static string LinkOf(Guid store) => $"https://wintergerst.sharepoint.com/sites/filialen/{store:N}";

    private static async Task SetAsync(PortalApi api, Guid store)
    {
        using var response = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{store}", Hanna, new { url = LinkOf(store) });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Links for the stores A, B and C (D is closed and has one as well); Erika has store A, Ben store B.</summary>
    private async Task<PortalApi> StartUpAsync()
    {
        var api = await StartAsync(postgres);
        foreach (var store in new[] { StoreA, StoreB, StoreC, StoreD })
        {
            await SetAsync(api, store);
        }

        return api;
    }

    private static async Task<List<string>> NumbersAsync(PortalApi api, Guid person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-folders", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return [.. (await DataAsync(response)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("number").GetString()!)];
    }

    [Fact]
    public async Task Everybody_sees_the_folder_of_the_own_main_store_and_no_other_and_never_a_closed_store()
    {
        await using var api = await StartUpAsync();

        (await NumbersAsync(api, Erika)).ShouldBe(["017"]);
        (await NumbersAsync(api, Ben)).ShouldBe(["018"]);
        (await NumbersAsync(api, Guid.NewGuid())).ShouldBeEmpty(); // a person the portal does not know has no store
    }

    [Fact]
    public async Task A_store_without_a_link_is_not_listed()
    {
        await using var api = await StartAsync(postgres);
        await SetAsync(api, StoreB);

        (await NumbersAsync(api, Erika)).ShouldBeEmpty(); // store A has no link
        (await NumbersAsync(api, Ben)).ShouldBe(["018"]);
    }

    [Fact]
    public async Task The_privilege_without_a_limit_shows_all_open_stores_and_with_stores_those_plus_the_own()
    {
        await using var api = await StartUpAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.StoreFolderRead)); // a special role: all folders
        api.Grant(It, new TestGrant(PortalPrivileges.StoreFolderRead, StoreIds: [StoreC])); // store C and the own store A

        (await NumbersAsync(api, Revisor)).ShouldBe(["017", "018", "019"]);
        (await NumbersAsync(api, It)).ShouldBe(["017", "019"]);
    }

    [Fact]
    public async Task District_and_regional_leaders_see_all_folders_without_any_privilege()
    {
        await using var api = await StartUpAsync();
        var structure = new
        {
            districts = new object[] { new { id = District, name = "Süd", leaderIds = new[] { Ben } } },
            regions = new object[] { new { id = Region, districtId = District, name = "West", leaderIds = new[] { Revisor } } },
            stores = new object[] { new { storeId = StoreA, districtId = District, regionId = (Guid?)Region } },
        };
        using var saved = await api.SendAsync(HttpMethod.Put, "/api/logbook/structure", Hanna, structure);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());

        (await NumbersAsync(api, Ben)).ShouldBe(["017", "018", "019"]);
        (await NumbersAsync(api, Revisor)).ShouldBe(["017", "018", "019"]);
        (await NumbersAsync(api, Erika)).ShouldBe(["017"]); // a store manager only sees the own
    }

    [Fact]
    public async Task The_list_says_which_one_is_the_own_and_whether_the_person_may_maintain_links()
    {
        await using var api = await StartUpAsync();
        api.Grant(Revisor, TestGrant.Everywhere(PortalPrivileges.StoreFolderRead), TestGrant.Everywhere(PortalPrivileges.StoreFolderManage));

        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-folders", Revisor);
        var data = await DataAsync(response);

        data.GetProperty("canManage").GetBoolean().ShouldBeTrue();
        var items = data.GetProperty("items").EnumerateArray().ToList();
        items.Single(i => i.GetProperty("isOwn").GetBoolean()).GetProperty("number").GetString().ShouldBe("017");
        items[0].GetProperty("url").GetString().ShouldBe(LinkOf(StoreA));
        using var plain = await api.SendAsync(HttpMethod.Get, "/api/store-folders", Erika);
        (await DataAsync(plain)).GetProperty("canManage").GetBoolean().ShouldBeFalse();
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/store-folders", null);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------ maintaining

    [Theory]
    [InlineData("http://wintergerst.sharepoint.com/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://wintergerst.sharepoint.com/a b")]
    [InlineData("https://user:pass@wintergerst.sharepoint.com/x")]
    [InlineData("/sites/filialen")]
    [InlineData("  ")]
    public async Task Only_a_full_https_link_without_credentials_is_taken(string url)
    {
        await using var api = await StartAsync(postgres);

        using var response = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{StoreA}", Hanna, new { url });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await NumbersAsync(api, Erika)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_link_is_replaced_and_removed_and_the_maintenance_list_shows_stores_without_a_link()
    {
        await using var api = await StartAsync(postgres);
        await SetAsync(api, StoreA);
        using var change = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{StoreA}", Hanna, new { url = "https://onedrive.example.com/neu" });
        change.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var list = await api.SendAsync(HttpMethod.Get, "/api/store-folders/admin", Hanna);
        var stores = (await DataAsync(list)).EnumerateArray().ToList();
        stores.Count.ShouldBe(3); // A, B, C: D is closed
        stores.Single(s => s.GetProperty("number").GetString() == "017").GetProperty("url").GetString().ShouldBe("https://onedrive.example.com/neu");
        stores.Single(s => s.GetProperty("number").GetString() == "018").GetProperty("url").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);

        using var delete = await api.SendAsync(HttpMethod.Delete, $"/api/store-folders/{StoreA}", Hanna);
        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await NumbersAsync(api, Erika)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Maintaining_follows_the_privilege_and_its_stores()
    {
        await using var api = await StartAsync(postgres);
        api.Grant(Ben, new TestGrant(PortalPrivileges.StoreFolderManage, StoreIds: [StoreB]));
        var body = new { url = "https://wintergerst.sharepoint.com/x" };

        using var inReach = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{StoreB}", Ben, body);
        using var outOfReach = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{StoreA}", Ben, body);
        using var unknown = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{Guid.NewGuid()}", Ben, body);
        using var noRight = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{StoreA}", Erika, body);
        using var anonymous = await api.SendAsync(HttpMethod.Put, $"/api/store-folders/{StoreA}", null, body);
        using var deleteOut = await api.SendAsync(HttpMethod.Delete, $"/api/store-folders/{StoreA}", Ben);
        using var adminNoRight = await api.SendAsync(HttpMethod.Get, "/api/store-folders/admin", Erika);
        using var admin = await api.SendAsync(HttpMethod.Get, "/api/store-folders/admin", Ben);

        inReach.StatusCode.ShouldBe(HttpStatusCode.OK);
        outOfReach.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        noRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        deleteOut.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        adminNoRight.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await DataAsync(admin)).GetArrayLength().ShouldBe(1); // only store B
    }

    [Theory]
    [InlineData("https://wintergerst.sharepoint.com/sites/filialen/017", true)]
    [InlineData("https://1drv.ms/f/s!abc", true)]
    [InlineData("http://x.de/a", false)]
    [InlineData(null, false)]
    public void The_rules_of_a_link(string? url, bool fine) => (StoreFolderRules.UrlProblem(url) is null).ShouldBe(fine);
}
