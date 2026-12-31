using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;

var builder = DistributedApplication.CreateBuilder(args);

// The Aspire CLI starts AppHost.exe directly (no launchSettings, so the environment is not "Development" and the user secrets would not be read):
// read them explicitly. Local values only (e.g. the Postgres password below); nothing secret is in the code or in a file of the repository.
builder.Configuration.AddUserSecrets(typeof(AppHostExtensions).Assembly, optional: true);

// Service-to-service authentication: every service has its own key pair (new at every start of the landscape). It signs short-lived
// tokens with its private key; the services it calls only get its public key and the roles it may use there (ServiceAuth section).
var accessKey = ServiceKey.Create();
var notificationsKey = ServiceKey.Create();
var workforceKey = ServiceKey.Create();
var portalKey = ServiceKey.Create();

// Fixed local ports for the four services the frontend talks to (Frontend/proxy.conf.json points at them), so nothing has to be copied from
// the dashboard after a restart. The AppHost test switches this off (--Ports:Fixed=false) and uses free ports.
var fixedPorts = !string.Equals(builder.Configuration["Ports:Fixed"], "false", StringComparison.OrdinalIgnoreCase);

// Local seed (roles and an HR team in Access) so a fresh start is usable; the end-to-end tests switch it off (--Seed:Development=false) because they
// need the colleagues without HR rights.
var developmentSeed = !string.Equals(builder.Configuration["Seed:Development"], "false", StringComparison.OrdinalIgnoreCase);

// One PostgreSQL instance, one database per service (own schema inside, no cross-schema joins).
// Locally the data survives a restart: it lives in a named Docker volume. A volume keeps the password it was created with, so the password must not
// change between starts: it comes from the user secrets of the AppHost (key Parameters:postgres-password, set once, never in code):
//   dotnet user-secrets set "Parameters:postgres-password" "<any password>" --id newworld-apphost
// To start the local data from scratch: stop the AppHost, "docker volume rm newworld-postgres-data-local" (and remove the stopped postgres container).
// Switch off with --Volumes:Persistent=false (the AppHost tests do: they start with an empty database and a generated password).
var persistentData = !string.Equals(builder.Configuration["Volumes:Persistent"], "false", StringComparison.OrdinalIgnoreCase);
var postgres = persistentData
    ? builder.AddPostgres("postgres", password: builder.AddParameter("postgres-password", secret: true)).WithDataVolume("newworld-postgres-data-local")
    : builder.AddPostgres("postgres");

// Service Bus emulator (accepts the emulator EULA; decided by the project owner on 2026-10-21).
// The topology (topics, queues, subscriptions with filters) is the same as in infra/servicebus.bicep; a test compares both and the
// message catalogue (tests/Architecture.Tests/ServiceBusTopologyTests.cs).
var serviceBus = builder.AddAzureServiceBus("servicebus").RunAsEmulator(emulator =>
    emulator.WithConfigurationFile(Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "infra", "servicebus-emulator.json"))));

// WireMock.Net stands in for Business Central: the same mapping files as the tests (tests/Fixtures/Bc).
// The "e2e-landscape" scenario delivers one store, eight employees (six colleagues and the demo regional and district leader) and the PIN check; tests add absence scenarios through the admin API.
var bcLive = BcLive.Read(builder.Configuration);
var mappings = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "tests", "Fixtures", "Bc", "e2e-landscape"));
if (bcLive is not null)
{
    mappings = bcLive.MappingsWithOwnPerson(mappings, Path.Combine(builder.AppHostDirectory, "obj", "bc-mock-live"));
}

var bcMock = builder.AddContainer("bc-mock", "sheyenrath/wiremock.net", "2.19.0")
    .WithBindMount(mappings, "/app/__admin/mappings", isReadOnly: true)
    .WithArgs("--ReadStaticMappings", "true")
    .WithHttpEndpoint(targetPort: 80, name: "http");

var bcIntegrationDb = postgres.AddDatabase("bcintegration");
var accessDb = postgres.AddDatabase("access");
var notificationsDb = postgres.AddDatabase("notifications");
var workforceDb = postgres.AddDatabase("workforce");
var portalDb = postgres.AddDatabase("portal");

var bcIntegration = builder.AddProject<Projects.BcIntegration_Api>("bc-integration-api")
    .WithReference(bcIntegrationDb).WaitFor(bcIntegrationDb)
    .WithReference(serviceBus).WaitFor(serviceBus)
    // BC fake: paths of the assumed custom API pages (TODO(BC-Modell)) and a dummy token (allowed in Development only).
    .WithEnvironment("Bc__BaseUrl", ReferenceExpression.Create($"{bcMock.GetEndpoint("http")}/"))
    .WithEnvironment("Bc__CompanyId", "test-company")
    .WithEnvironment("Bc__StoresPath", "test/stores/v1.0/companies({companyId})/stores")
    .WithEnvironment("Bc__EmployeesFromCards", bcLive is { Cards: false } ? "false" : "true")
    .WithEnvironment("Bc__AbsencesPath", "test/absences/v1.0/companies({companyId})/employeeAbsences")
    // PIN check: SOAP codeunit Zeiterfassung.GetStatus (like the HR tool), at .../WS/{company}/Codeunit/Zeiterfassung.
    .WithEnvironment("Bc__SoapBaseUrl", ReferenceExpression.Create($"{bcMock.GetEndpoint("http")}/WS/"))
    .WithEnvironment("Bc__CompanyName", "test-company")
    .WithEnvironment("Bc__Credential", "LocalFake")
    // Only Access may call BC Integration (PIN check for the login).
    .WithServiceIdentity("bc-integration")
    .WithServicePeer("access", accessKey, "BcIntegration.Pin.Verify")
    // Workforce reads the time stamps for the monthly overview and stamps for the signed-in person.
    .WithServicePeer("workforce", workforceKey, "BcIntegration.TimeEntries.Read", "BcIntegration.TimeClock.Use", "BcIntegration.Vacation.Use", "BcIntegration.Vacation.Approve",
        "BcIntegration.Cards.Read", "BcIntegration.Roster.Read")
    .WaitFor(bcMock)
    .WithHttpHealthCheck("/health/ready");

// Optional: PIN check and time clock against the real BC (off unless BcLive:Enabled, see BcLive.cs).
bcLive?.Apply(bcIntegration, builder.AddParameter("bc-live-client-secret", secret: true));

var access = builder.AddProject<Projects.Access_Api>("access-api")
    .WithReference(accessDb).WaitFor(accessDb)
    .WithServiceIdentity("access", accessKey)
    // Workforce and Notifications register their privilege catalogue with Access and rebuild their permission copy from it.
    .WithServicePeer("workforce", workforceKey, "Access.Catalog.Register", "Access.Permissions.Read")
    .WithServicePeer("notifications", notificationsKey, "Access.Catalog.Register", "Access.Permissions.Read")
    .WithServicePeer("portal", portalKey, "Access.Catalog.Register", "Access.Permissions.Read")
    // First administrator (receives the built-in administrator role once the employee copy arrives).
    .WithEnvironment("Access__BootstrapAdministrators__0", "10099")
    // Local seed: the roles of docs/rollen.json and the HR team (Ben Kollege, 10044: approves vacation for everybody), so a fresh start is usable.
    .WithDevelopmentSeed(developmentSeed, Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "docs", "rollen.json")), "10044")
    // Demo leaders without the administrator role (PIN 4711 like the others): Max Filialleiter (10043) store manager of F017, Rita Regionalleitung (10051), Bernd Bezirksleitung (10052).
    .WithDemoLeaders(developmentSeed)
    // Login: PIN check through BC Integration.
    .WithEnvironment("BcIntegration__BaseUrl", bcIntegration.GetEndpoint("http"))
    .WithReference(serviceBus).WaitFor(serviceBus)
    .WithFixedPort(5101, fixedPorts)
    .WithHttpHealthCheck("/health/ready");
bcLive?.MakeOwnPersonAdministrator(access);

builder.AddProject<Projects.Notifications_Api>("notifications-api")
    .WithReference(notificationsDb).WaitFor(notificationsDb)
    .WithServiceIdentity("notifications", notificationsKey)
    .WithReference(serviceBus).WaitFor(serviceBus)
    .WithAccess(access)
    .WithFixedPort(5104, fixedPorts)
    .WithHttpHealthCheck("/health/ready");

var workforce = builder.AddProject<Projects.Workforce_Api>("workforce-api")
    .WithReference(workforceDb).WaitFor(workforceDb)
    .WithServiceIdentity("workforce", workforceKey)
    .WithEnvironment("BcIntegration__BaseUrl", bcIntegration.GetEndpoint("http"))
    .WithReference(serviceBus).WaitFor(serviceBus)
    .WithAccess(access)
    .WithFixedPort(5102, fixedPorts)
    .WithHttpHealthCheck("/health/ready");

// ClamAV scans the uploaded medical certificates (clamd, INSTREAM). The E2E tests switch it off (ClamAv:Enabled=false): the first start
// downloads signatures and takes a while, and without a host Workforce uses the accept-everything placeholder in Development/Testing.
// Until clamd answers, /health/ready of Workforce reports Degraded and uploads are refused (fail closed).
if (!string.Equals(builder.Configuration["ClamAv:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
{
    var clamav = builder.AddContainer("clamav", "clamav/clamav", "1.4")
        .WithEndpoint(targetPort: 3310, name: "clamd", scheme: "tcp")
        .WithVolume("newworld-clamav-signatures", "/var/lib/clamav"); // signatures survive a restart
    workforce
        .WithEnvironment("Workforce__Certificates__Scanner__Host", clamav.GetEndpoint("clamd").Property(EndpointProperty.Host))
        .WithEnvironment("Workforce__Certificates__Scanner__Port", clamav.GetEndpoint("clamd").Property(EndpointProperty.Port))
        .WaitFor(clamav);
}

builder.AddProject<Projects.Portal_Api>("portal-api")
    .WithReference(portalDb).WaitFor(portalDb)
    .WithServiceIdentity("portal", portalKey)
    .WithReference(serviceBus).WaitFor(serviceBus)
    .WithAccess(access)
    // Berichtsheft hierarchy for the demo: one district and one region with the store of the demo store manager, led by the demo leaders.
    .WithDemoLogbookHierarchy(developmentSeed)
    .WithFixedPort(5103, fixedPorts)
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();

internal static class AppHostExtensions
{
    /// <summary>Gives Access the local seed (role file and the personnel number of the HR person); nothing if <paramref name="enabled"/> is false.</summary>
    public static IResourceBuilder<ProjectResource> WithDevelopmentSeed(this IResourceBuilder<ProjectResource> access, bool enabled, string roleFile, string hrPersonnelNumber) =>
        enabled
            ? access.WithEnvironment("Access__DevelopmentSeed__RoleFile", roleFile).WithEnvironment("Access__DevelopmentSeed__HrPersonnelNumbers__0", hrPersonnelNumber)
            : access;

    /// <summary>Gives the demo leaders their roles in Access (the store manager only for the own store); nothing if <paramref name="enabled"/> is false.</summary>
    public static IResourceBuilder<ProjectResource> WithDemoLeaders(this IResourceBuilder<ProjectResource> access, bool enabled) =>
        enabled
            ? access
                .WithEnvironment("Access__DevelopmentSeed__Assignments__0", "10043:Filialleitung:home")
                .WithEnvironment("Access__DevelopmentSeed__Assignments__1", "10051:Regionalleitung")
                .WithEnvironment("Access__DevelopmentSeed__Assignments__2", "10052:Bezirksleitung")
            : access;

    /// <summary>Lets the Portal set up the hierarchy of the Berichtsheft for the demo leaders; nothing if <paramref name="enabled"/> is false.</summary>
    public static IResourceBuilder<ProjectResource> WithDemoLogbookHierarchy(this IResourceBuilder<ProjectResource> portal, bool enabled) =>
        enabled
            ? portal
                .WithEnvironment("Portal__DevelopmentSeed__Logbook__StoreNumbers__0", "F017")
                .WithEnvironment("Portal__DevelopmentSeed__Logbook__RegionalLeader", "10051")
                .WithEnvironment("Portal__DevelopmentSeed__Logbook__DistrictLeader", "10052")
            : portal;

    /// <summary>The http endpoint of a project listens on a fixed port (the dev proxy of the frontend knows it); ignored when <paramref name="enabled"/> is false.</summary>
    public static IResourceBuilder<ProjectResource> WithFixedPort(this IResourceBuilder<ProjectResource> project, int port, bool enabled) =>
        enabled ? project.WithEndpoint("http", endpoint => endpoint.Port = port) : project;

    /// <summary>
    /// A service validates people's tokens against Access (discovery/JWKS, plain http locally) and registers its privilege catalogue
    /// there with its signed service token (see <see cref="WithServiceIdentity{T}"/>).
    /// </summary>
    public static IResourceBuilder<T> WithAccess<T>(this IResourceBuilder<T> service, IResourceBuilder<ProjectResource> access)
        where T : IResourceWithEnvironment, IResourceWithWaitSupport => service
            .WithEnvironment("Authentication__Authority", access.GetEndpoint("http"))
            .WithEnvironment("Authentication__Audience", "newworld")
            .WithEnvironment("Authentication__RequireHttpsMetadata", "false")
            .WithEnvironment("Access__BaseUrl", access.GetEndpoint("http"));

    /// <summary>This service's name (token audience) and, if it calls other services, its private key.</summary>
    public static IResourceBuilder<T> WithServiceIdentity<T>(this IResourceBuilder<T> service, string name, ServiceKey? key = null)
        where T : IResourceWithEnvironment
    {
        service.WithEnvironment("ServiceAuth__Name", name);
        return key is null ? service : service.WithEnvironment("ServiceAuth__PrivateKey", key.PrivateKey);
    }

    /// <summary>Lets the service <paramref name="peer"/> call this one: its public key and the roles it may use.</summary>
    public static IResourceBuilder<T> WithServicePeer<T>(this IResourceBuilder<T> service, string peer, ServiceKey key, params string[] roles)
        where T : IResourceWithEnvironment
    {
        service.WithEnvironment($"ServiceAuth__Peers__{peer}__PublicKeys__0", key.PublicKey);
        for (var i = 0; i < roles.Length; i++)
        {
            service.WithEnvironment($"ServiceAuth__Peers__{peer}__Roles__{i}", roles[i]);
        }

        return service;
    }
}

/// <summary>ECDSA P-256 key pair in the format of the ServiceAuth configuration (base64 PKCS#8 / SubjectPublicKeyInfo).</summary>
internal sealed record ServiceKey(string PrivateKey, string PublicKey)
{
    public static ServiceKey Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new ServiceKey(Convert.ToBase64String(key.ExportPkcs8PrivateKey()), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }
}
