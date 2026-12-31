using System.Net;
using System.Text.Json;
using Portal.Core;
using Shared.Testing;
using static Portal.Api.Tests.PortalApi;

namespace Portal.Api.Tests;

/// <summary>The short codes of the stores: Hanna is the administration, Erika may manage store A only, Ben has no privilege.</summary>
public sealed class StoreCodeEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static async Task<HttpStatusCode> PutAsync(PortalApi api, Guid? person, params (Guid Store, string? Code)[] items)
    {
        using var response = await api.SendAsync(HttpMethod.Put, "/api/store-codes", person, new { items = items.Select(i => new { storeId = i.Store, code = i.Code }) });
        return response.StatusCode;
    }

    private static async Task<List<(string?, string?)>> CodesAsync(PortalApi api, Guid person)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/store-codes", person);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return [.. (await DataAsync(response)).EnumerateArray().Select(e => (e.GetProperty("code").GetString(), e.GetProperty("storeNumber").GetString()))];
    }

    [Fact]
    public async Task Codes_are_kept_in_upper_case_and_every_signed_in_person_reads_them()
    {
        await using var api = await StartAsync(postgres);

        (await PutAsync(api, Hanna, (StoreA, " ho "), (StoreB, "MUC"))).ShouldBe(HttpStatusCode.NoContent);

        (await CodesAsync(api, Ben)).Select(c => c.Item1).ShouldBe(["HO", "MUC"]);
        (await CodesAsync(api, Ben))[0].Item2.ShouldBe("017");
        using var list = await api.SendAsync(HttpMethod.Get, "/api/store-registers", Hanna);
        (await DataAsync(list)).GetProperty("stores").EnumerateArray().Select(s => s.GetProperty("code").GetString()).ShouldBe(["HO", "MUC", null]);
    }

    [Fact]
    public async Task Two_stores_can_swap_codes_and_an_empty_code_removes_it()
    {
        await using var api = await StartAsync(postgres);
        await PutAsync(api, Hanna, (StoreA, "HO"), (StoreB, "MUC"));

        (await PutAsync(api, Hanna, (StoreA, "MUC"), (StoreB, "HO"))).ShouldBe(HttpStatusCode.NoContent);
        (await CodesAsync(api, Hanna)).Single(c => c.Item1 == "MUC").Item2.ShouldBe("017");

        (await PutAsync(api, Hanna, (StoreA, ""))).ShouldBe(HttpStatusCode.NoContent);
        (await CodesAsync(api, Hanna)).Select(c => c.Item1).ShouldBe(["HO"]);
    }

    [Fact]
    public async Task A_code_belongs_to_one_store_and_nothing_is_saved_otherwise()
    {
        await using var api = await StartAsync(postgres);
        await PutAsync(api, Hanna, (StoreA, "HO"));

        (await PutAsync(api, Hanna, (StoreB, "ho"))).ShouldBe(HttpStatusCode.Conflict);
        (await PutAsync(api, Hanna, (StoreB, "X"), (StoreC, "x"))).ShouldBe(HttpStatusCode.Conflict);
        (await PutAsync(api, Hanna, (StoreB, "OK"), (StoreC, new string('X', 21)))).ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await PutAsync(api, Hanna)).ShouldBe(HttpStatusCode.UnprocessableEntity);

        (await CodesAsync(api, Hanna)).Select(c => c.Item1).ShouldBe(["HO"]);
    }

    [Fact]
    public async Task Changing_needs_the_privilege_for_every_store_and_reading_a_sign_in()
    {
        await using var api = await StartAsync(postgres);
        api.Grant(Erika, new TestGrant(PortalPrivileges.StoreRegisterManage, StoreIds: [StoreA]));

        (await PutAsync(api, Erika, (StoreA, "HO"))).ShouldBe(HttpStatusCode.NoContent);
        (await PutAsync(api, Erika, (StoreA, "A"), (StoreB, "B"))).ShouldBe(HttpStatusCode.Forbidden);
        (await PutAsync(api, Ben, (StoreA, "B"))).ShouldBe(HttpStatusCode.Forbidden);
        (await PutAsync(api, null, (StoreA, "B"))).ShouldBe(HttpStatusCode.Unauthorized);
        using var anonymous = await api.SendAsync(HttpMethod.Get, "/api/store-codes", null);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        (await CodesAsync(api, Hanna)).Select(c => c.Item1).ShouldBe(["HO"]);
    }
}
