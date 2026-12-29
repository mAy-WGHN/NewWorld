using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Local switch `BcLive:Enabled`: PIN check and time clock (both SOAP codeunit Zeiterfassung) go to the real Business Central, everything else
/// stays the fake. Stamps are then real. All values come from the user secrets of the AppHost (know-how.md).
/// </summary>
internal sealed record BcLive(string TenantId, string Environment, string CompanyName, string ClientId, string PersonnelNumber, string Name)
{
    public static BcLive? Read(IConfiguration configuration)
    {
        // BcLive:Blocked is for the end-to-end tests: they read the same user secrets and must never reach the real BC. An own key, because
        // no user secret sets it (the secrets would win over an argument for BcLive:Enabled).
        if (string.Equals(configuration["BcLive:Blocked"], "true", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(configuration["BcLive:Enabled"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string Required(string key) => configuration[$"BcLive:{key}"] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"BcLive:Enabled is set but BcLive:{key} is missing in the user secrets of the AppHost.");

        return new BcLive(Required("TenantId"), Required("Environment"), Required("CompanyName"), Required("ClientId"), Required("PersonnelNumber"), Required("Name"));
    }

    public void Apply(IResourceBuilder<ProjectResource> bcIntegration, IResourceBuilder<ParameterResource> clientSecret) => bcIntegration
        .WithEnvironment("Bc__SoapBaseUrl", $"https://api.businesscentral.dynamics.com/v2.0/{TenantId}/{Environment}/WS/")
        .WithEnvironment("Bc__CompanyName", CompanyName)
        .WithEnvironment("Bc__SoapCredential", "Default")
        .WithEnvironment("AZURE_TENANT_ID", TenantId)
        .WithEnvironment("AZURE_CLIENT_ID", ClientId)
        .WithEnvironment("AZURE_CLIENT_SECRET", clientSecret);

    /// <summary>
    /// The own person is an administrator of the local Access (next to the demo administrator, who cannot sign in while the PIN goes to the real
    /// BC). So new rights work at once, although a seeded role of an older local database does not get them.
    /// </summary>
    public void MakeOwnPersonAdministrator(IResourceBuilder<ProjectResource> access) =>
        access.WithEnvironment("Access__BootstrapAdministrators__1", PersonnelNumber);

    /// <summary>
    /// The master data stay the fake, but Access only lets known people sign in: a copy of the mappings (outside the repository files, in obj)
    /// with the own person added to the demo employees.
    /// </summary>
    public string MappingsWithOwnPerson(string mappings, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(mappings, "*.json"))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }

        var path = Path.Combine(target, "employees.json");
        var mapping = JsonNode.Parse(File.ReadAllText(path))!;
        var employees = mapping["Response"]!["BodyAsJson"]!["value"]!.AsArray();
        if (employees.All(e => (string?)e!["number"] != PersonnelNumber))
        {
            var own = employees.First(e => (string?)e!["storeNumber"] == "F017")!.DeepClone();
            own["id"] = "cccccccc-0000-0000-0000-000000000001";
            own["number"] = PersonnelNumber;
            own["displayName"] = Name;
            employees.Add(own);
            File.WriteAllText(path, mapping.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        return target;
    }
}
