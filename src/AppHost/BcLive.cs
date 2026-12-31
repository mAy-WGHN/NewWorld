using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Local switch `BcLive:Enabled`: PIN check, time clock and paid hours (SOAP) and, with `BcLive:CompanyId`, the stamps of the month go to the real Business Central (with `BcLive:Stores` also number and name of the stores), everything else
/// stays the fake. Stamps are then real. All values come from the user secrets of the AppHost (know-how.md).
/// </summary>
internal sealed record BcLive(string TenantId, string Environment, string CompanyName, string ClientId, string PersonnelNumber, string Name, string? CompanyId, bool Stores, bool Cards, IReadOnlyDictionary<string, string> TestPeople)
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

        return new BcLive(Required("TenantId"), Required("Environment"), Required("CompanyName"), Required("ClientId"), Required("PersonnelNumber"), Required("Name"),
            configuration["BcLive:CompanyId"] is { Length: > 0 } companyId ? companyId : null,
            string.Equals(configuration["BcLive:Stores"], "true", StringComparison.OrdinalIgnoreCase),
            // Needs version 1.4.0.0 of the extension in BC; then all employees are the real ones and the fake people are no longer read.
            configuration["BcLive:CompanyId"] is { Length: > 0 } && string.Equals(configuration["BcLive:Cards"], "true", StringComparison.OrdinalIgnoreCase),
            // BcLive:TestPeople:<personnel number> = <name>: further real people who may sign in locally, with their own PIN and without special rights.
            configuration.GetSection("BcLive:TestPeople").GetChildren().Where(c => !string.IsNullOrWhiteSpace(c.Value)).ToDictionary(c => c.Key, c => c.Value!));
    }

    public void Apply(IResourceBuilder<ProjectResource> bcIntegration, IResourceBuilder<ParameterResource> clientSecret)
    {
        // Without the company ID the own person has no stamps: the fake does not know them, and made-up stamps next to real hours would mislead.
        if (CompanyId is not null)
        {
            bcIntegration
                .WithEnvironment("Bc__ExtensionBaseUrl", $"https://api.businesscentral.dynamics.com/v2.0/{TenantId}/{Environment}/api/")
                .WithEnvironment("Bc__ExtensionCompanyId", CompanyId);
        }

        // Off by default: if BC refuses the codeunit, the whole master data comparison fails, also for the fake people.
        if (Stores)
        {
            bcIntegration.WithEnvironment("Bc__StoresFromCodeunit", "true");
        }

        bcIntegration
            .WithEnvironment("Bc__SoapBaseUrl", $"https://api.businesscentral.dynamics.com/v2.0/{TenantId}/{Environment}/WS/")
            .WithEnvironment("Bc__CompanyName", CompanyName)
            .WithEnvironment("Bc__SoapCredential", "Default")
            .WithEnvironment("AZURE_TENANT_ID", TenantId)
            .WithEnvironment("AZURE_CLIENT_ID", ClientId)
            .WithEnvironment("AZURE_CLIENT_SECRET", clientSecret);
    }

    /// <summary>
    /// The own person is an administrator of the local Access (next to the demo administrator, who cannot sign in while the PIN goes to the real
    /// BC). So new rights work at once, although a seeded role of an older local database does not get them.
    /// </summary>
    public void MakeOwnPersonAdministrator(IResourceBuilder<ProjectResource> access) =>
        access.WithEnvironment("Access__BootstrapAdministrators__1", PersonnelNumber);

    /// <summary>
    /// The master data stay the fake, but Access only lets known people sign in: a copy of the mappings (outside the repository files, in obj)
    /// with the own person and the further test people added to the demo employees.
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
        var template = employees.First(e => (string?)e!["storeNumber"] == "F017")!;
        Add("cccccccc-0000-0000-0000-000000000001", PersonnelNumber, Name);
        foreach (var (number, name) in TestPeople)
        {
            // The ID follows from the number, so it stays the same at every start (the local database keeps it).
            Add($"cccccccc-0000-0000-0001-{number.PadLeft(12, '0')}", number, name);
        }

        File.WriteAllText(path, mapping.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return target;

        void Add(string id, string number, string name)
        {
            if (employees.All(e => (string?)e!["number"] != number))
            {
                var person = template.DeepClone();
                person["id"] = id;
                person["number"] = number;
                person["displayName"] = name;
                employees.Add(person);
            }
        }
    }
}
