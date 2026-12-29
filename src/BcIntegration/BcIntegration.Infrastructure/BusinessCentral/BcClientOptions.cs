namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>
/// Access to Business Central (section <c>Bc</c>). Credentials never live here: the token comes from a
/// <see cref="Azure.Core.TokenCredential"/> (managed identity / environment / user secrets).
/// </summary>
public sealed class BcClientOptions
{
    public const string ConfigurationSection = "Bc";

    /// <summary>API root, e.g. <c>https://api.businesscentral.dynamics.com/v2.0/{tenant}/{environment}/api/</c>.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>BC company ID, inserted for <c>{companyId}</c> in the paths.</summary>
    public string CompanyId { get; set; } = "";

    /// <summary>Token scope for BC.</summary>
    public string Scope { get; set; } = "https://api.businesscentral.dynamics.com/.default";

    /// <summary>Credential kind for <c>TokenCredentialFactory</c> (<c>ManagedIdentity</c> or default chain).</summary>
    public string? Credential { get; set; }

    /// <summary>
    /// Own credential kind for the SOAP web services; empty: <see cref="Credential"/>. Local development uses it to send PIN check and time
    /// clock to the real BC while the API pages stay a local fake, which then never sees a real token.
    /// </summary>
    public string? SoapCredential { get; set; }

    /// <summary>Standard API v2.0 employees. TODO(BC-Modell): store, position code, employment type and hours need a custom API page.</summary>
    public string EmployeesPath { get; set; } = "v2.0/companies({companyId})/employees";

    /// <summary>LSC stores. TODO(BC-Modell): no standard API; custom API page path required.</summary>
    public string StoresPath { get; set; } = "";

    /// <summary>Staff employees of the extension "WGHN Inventur API" (page 50403): maps the personnel number to the number its stamps are booked under.</summary>
    public string StaffEmployeesPath { get; set; } = "wghn/inventory/v1.0/companies({companyId})/staffEmployees";

    /// <summary>Raw time stamps of the extension "WGHN Inventur API" (page 50402).</summary>
    public string TimeEntriesPath { get; set; } = "wghn/inventory/v1.0/companies({companyId})/timeEntries";

    /// <summary>Vacation accounts of the extension "WGHN Inventur API" (page 50404): per person and vacation year, with taken, pending and remaining days as BC calculates them.</summary>
    public string VacationAccountsPath { get; set; } = "wghn/inventory/v1.0/companies({companyId})/vacationAccounts";

    /// <summary>Absence entries with approval status of the extension "WGHN Inventur API" (page 50405).</summary>
    public string VacationRequestsPath { get; set; } = "wghn/inventory/v1.0/companies({companyId})/vacationRequests";

    /// <summary>Employee absences with external ID. TODO(BC-Modell): custom API page path required.</summary>
    public string AbsencesPath { get; set; } = "";

    /// <summary>
    /// Root of the SOAP web services, e.g. <c>https://api.businesscentral.dynamics.com/v2.0/{tenant}/{environment}/WS/</c>. The PIN check calls
    /// <c>{SoapBaseUrl}{CompanyName}/Codeunit/Zeiterfassung</c> (codeunit <c>Zeiterfassung</c>, function <c>GetStatus</c>), exactly like the HR tool.
    /// </summary>
    public Uri? SoapBaseUrl { get; set; }

    /// <summary>BC company <b>name</b> for the SOAP URL (e.g. <c>WGHN</c>); the API paths use <see cref="CompanyId"/> instead.</summary>
    public string CompanyName { get; set; } = "";

    /// <summary>BC cause-of-absence codes per absence type (codes seen in the BC export: KRANK, URLAUB).</summary>
    public Dictionary<string, string> AbsenceTypeCodes { get; set; } = new(StringComparer.Ordinal)
    {
        ["Sickness"] = "KRANK",
        ["Vacation"] = "URLAUB",
    };

    /// <summary>TODO(BC-Modell): BC approval states per absence status; unmapped statuses are sent by name.</summary>
    public Dictionary<string, string> AbsenceStatusCodes { get; set; } = new(StringComparer.Ordinal);

    public BcRateLimitOptions RateLimit { get; set; } = new();

    public BcResilienceOptions Resilience { get; set; } = new();
}

public sealed class BcResilienceOptions
{
    /// <summary>Retries of safe requests (GET) and of throttled writes (429).</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>Base delay of the exponential backoff; <c>Retry-After</c> of BC wins.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>How long the circuit stays open after repeated failures.</summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);
}
