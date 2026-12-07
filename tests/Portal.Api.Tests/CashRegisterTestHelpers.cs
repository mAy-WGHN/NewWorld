using System.Net;
using System.Text.Json;

namespace Portal.Api.Tests;

/// <summary>Setting a seal is a form: a photo (uploaded first by the same person) and who attached the seal. This does both steps.</summary>
internal static class CashRegisterTestHelpers
{
    /// <summary>Uploads a photo as the person; <c>null</c> if the person may not (no privilege).</summary>
    public static async Task<Guid?> TryPhotoAsync(PortalApi api, Guid person)
    {
        using var response = await api.UploadImageAsync(person, PortalApi.Png, "siegel.png", "/api/cash-registers/photos");
        return response.StatusCode == HttpStatusCode.Created ? (await PortalApi.DataAsync(response)).GetProperty("id").GetGuid() : null;
    }

    /// <summary>The body of the form: a fresh photo uploaded as the person, and by default the person is also the one who attached the seal.</summary>
    public static async Task<object> FormAsync(PortalApi api, Guid? person, Guid? sealedBy = null)
    {
        var photo = person is { } p ? await TryPhotoAsync(api, p) : null;
        return new { photoId = photo ?? Guid.NewGuid(), sealedBy = sealedBy ?? person ?? PortalApi.Hanna };
    }

    /// <summary>Sets (renews) the seal with the form; without a photo of their own a person gets a made-up id.</summary>
    public static async Task<HttpResponseMessage> SealAsync(PortalApi api, Guid id, Guid? person, Guid? sealedBy = null) =>
        await api.SendAsync(HttpMethod.Post, $"/api/cash-registers/{id}/seal", person, await FormAsync(api, person, sealedBy));

    /// <summary>Creates a cash register (<c>register</c>) or the key box (<c>keybox</c>) of a store like the Head Office does under "Filialen" (decision 66); the data of the answer.</summary>
    public static async Task<JsonElement> CreateStoreRegisterAsync(PortalApi api, Guid storeId, string name, string kind = "register", Guid? person = null)
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/store-registers", person ?? PortalApi.Hanna, new { storeId, name, kind });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await PortalApi.DataAsync(response);
    }

    /// <summary>Like <see cref="CreateStoreRegisterAsync"/>, only the id.</summary>
    public static async Task<Guid> CreateRegisterIdAsync(PortalApi api, Guid storeId, string name = "Kasse 1", string kind = "register") =>
        (await CreateStoreRegisterAsync(api, storeId, name, kind)).GetProperty("id").GetGuid();

    /// <summary>Changes an entry like the Head Office (rename or activate/deactivate).</summary>
    public static async Task<HttpResponseMessage> UpdateStoreRegisterAsync(PortalApi api, Guid id, object body, Guid? person = null) =>
        await api.SendAsync(HttpMethod.Put, $"/api/store-registers/{id}", person ?? PortalApi.Hanna, body);
}
