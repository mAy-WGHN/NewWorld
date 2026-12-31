using Shared.Infrastructure.Audit;
using Access.Contracts;
using BcIntegration.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Shared.Authorization;
using Shared.Infrastructure.Authorization;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;
using Shared.Messaging;
using Workforce.Core.Absences;
using Workforce.Core.Certificates;
using Workforce.Infrastructure.Certificates;
using Workforce.Infrastructure.Absences;
using Workforce.Infrastructure.Messaging;
using Workforce.Infrastructure.People;

namespace Workforce.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Connection string name of this service's database (provided by Aspire / user secrets, never in appsettings).</summary>
    public const string ConnectionName = "workforce";

    public static IServiceCollection AddWorkforceInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException($"ConnectionStrings:{ConnectionName} is not configured.");

        services.AddAudit<WorkforceAuditPersonLookup>(AuditExclusions.Configure);
        services.AddDbContext<WorkforceDbContext>((sp, options) => WorkforceDbContext.Configure(options, connectionString).UseAudit(sp));
        services.AddHealthChecks().AddDbContextCheck<WorkforceDbContext>("database");

        services.AddMessaging<WorkforceDbContext>(configuration, environment);
        services.AddPermissionCachePersistence<WorkforceDbContext>();

        // Permission copy from Access (decision 13). Subscription "workforce" on the PermissionsChanged topic.
        var options = configuration.GetSection(WorkforceOptions.ConfigurationSection).Get<WorkforceOptions>() ?? new WorkforceOptions();
        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IHolidayCalendar, GermanHolidayCalendar>();
        services.AddScoped<IAbsenceStore, EfAbsenceStore>();
        services.AddScoped<IPeopleDirectory, EfPeopleDirectory>();
        services.AddScoped<IEntitlementStore, EfEntitlementStore>();
        services.AddScoped<Workforce.Core.Employees.IEmployeeCardStore, Employees.EfEmployeeCardStore>();
        services.AddScoped<Workforce.Core.Employees.IReferenceLists, Employees.EfReferenceLists>();
        services.AddScoped<Workforce.Core.Employees.IPersonnelNumberSeries, Employees.EfPersonnelNumberSeries>();
        services.AddScoped<Workforce.Core.Employees.EmployeeService>();
        services.AddScoped<Workforce.Core.Employees.IEmployeeChangeStore, Employees.EfEmployeeChangeStore>();
        services.AddScoped<Workforce.Core.Employees.EmployeeChangeService>();
        services.AddScoped<IExtraVacationStore, EfExtraVacationStore>();
        services.AddScoped<IResponsibilityDirectory, EfResponsibilityDirectory>();
        services.AddScoped<IWorkforceMessages, OutboxWorkforceMessages>();
        services.AddScoped<Workforce.Core.Unavailability.IUnavailabilityStore, Unavailability.EfUnavailabilityStore>();
        services.TryAddScoped<Workforce.Core.Unavailability.IShiftLookup, Unavailability.NoShiftPlanning>();
        services.AddScoped<Workforce.Core.Unavailability.ShiftCoverage>();
        services.AddScoped<Workforce.Core.Unavailability.UnavailabilityService>();
        services.AddScoped<Workforce.Core.WorkingTime.IWorkingTimeStore, WorkingTime.EfWorkingTimeStore>();
        services.AddScoped<Workforce.Core.WorkingTime.IEmploymentLookup, WorkingTime.EfEmploymentLookup>();
        services.AddScoped<Workforce.Core.WorkingTime.WorkingTimeService>();
        services.AddScoped<AbsenceService>();

        // Medical certificates: encrypted in a separate storage (key from configuration), checked by type and size, reminders and retention in the background.
        var keySetting = $"{WorkforceOptions.ConfigurationSection}:Certificates:EncryptionKey";
        var encryptionKey = configuration[keySetting];
        if (string.IsNullOrWhiteSpace(encryptionKey))
        {
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException($"{keySetting} is not configured (base64 32 byte key; User Secrets / Key Vault).");
            }

            encryptionKey = CertificateFileProtector.NewKey(); // temporary key: files do not survive a restart
        }

        // Key ring for a rotation: EncryptionKey is the current key (id EncryptionKeyId, default 1); older keys stay under PreviousKeys:<id> until the
        // maintenance has encrypted every file anew (it logs how many are left). Errors name the settings only, never a value.
        var keyIdSetting = $"{WorkforceOptions.ConfigurationSection}:Certificates:EncryptionKeyId";
        var keyId = CertificateFileProtector.DefaultKeyId;
        if (!string.IsNullOrWhiteSpace(configuration[keyIdSetting]) && !byte.TryParse(configuration[keyIdSetting], out keyId))
        {
            throw new InvalidOperationException($"{keyIdSetting} must be a number from 0 to 255.");
        }

        var previousSetting = $"{WorkforceOptions.ConfigurationSection}:Certificates:PreviousKeys";
        var previousKeys = new Dictionary<byte, string>();
        foreach (var child in configuration.GetSection(previousSetting).GetChildren())
        {
            if (!byte.TryParse(child.Key, out var previousId) || string.IsNullOrWhiteSpace(child.Value))
            {
                throw new InvalidOperationException($"{previousSetting} must contain base64 keys named by their id (a number from 0 to 255).");
            }

            previousKeys[previousId] = child.Value;
        }

        services.AddSingleton(CertificateFileProtector.FromConfiguration(encryptionKey, keyId, previousKeys, keySetting));
        // The files live apart from the database and from the application files, under random names (a directory only this service can use).
        var storageSetting = $"{WorkforceOptions.ConfigurationSection}:Certificates:StoragePath";
        string storageRoot;
        if (string.IsNullOrWhiteSpace(configuration[storageSetting]))
        {
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException($"{storageSetting} is not configured (absolute path of a directory outside the application, only this service may access it).");
            }

            storageRoot = Path.Combine(Path.GetTempPath(), "newworld-workforce-certificates", Guid.NewGuid().ToString("N")); // like the key: gone with the restart
        }
        else
        {
            storageRoot = FileSystemCertificateStorage.ValidateRoot(configuration[storageSetting], environment.ContentRootPath, storageSetting);
        }

        services.AddSingleton<ICertificateFileStorage>(_ => new FileSystemCertificateStorage(storageRoot));
        services.AddScoped<CertificateFileCleanup>();
        services.AddScoped<ICertificateStore, EfCertificateStore>();
        AddMalwareScanner(services, configuration, environment);
        services.AddScoped<CertificateService>();
        services.AddPostgresAdvisoryLock<WorkforceDbContext>(); // periodic background work runs on one instance at a time
        services.AddHostedService<CertificateMaintenanceService>();
        services.AddHostedService<WorkingTime.WorkingTimeMaintenanceService>();
        services.AddScoped<WorkforceUnitOfWork>();

        // Time stamps come from BC through BC Integration (the only way to BC); calls carry a service token.
        services.AddHttpClient<Workforce.Core.TimeEntries.ITimeEntryGateway, TimeEntries.BcTimeEntryGateway>(http =>
                http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api"))
            .AddServiceToken(ServiceNames.BcIntegration);

        // Cards and rosters are only read, so the default retries are fine.
        services.AddHttpClient<Workforce.Core.Employees.IBcCardGateway, TimeEntries.BcCardGateway>(http =>
                http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api"))
            .AddServiceToken(ServiceNames.BcIntegration);
        services.AddHttpClient<Workforce.Core.Rosters.IRosterGateway, TimeEntries.BcRosterGateway>(http =>
                http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api"))
            .AddServiceToken(ServiceNames.BcIntegration);

        // Stamping writes: no automatic retry, a repeated stamp would be booked twice or refused.
        var timeClock = services.AddHttpClient<Workforce.Core.TimeEntries.ITimeClockGateway, TimeEntries.BcTimeClockGateway>(http =>
        {
            http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        timeClock.AddServiceToken(ServiceNames.BcIntegration);
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental
        timeClock.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        // Own vacation in BC: a request must not be filed twice, so no automatic retry either.
        var ownVacation = services.AddHttpClient<Workforce.Core.Absences.IOwnVacationGateway, TimeEntries.BcOwnVacationGateway>(http =>
        {
            http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        ownVacation.AddServiceToken(ServiceNames.BcIntegration);
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental
        ownVacation.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        // Approving in BC sends mails, so it is not repeated automatically either.
        var vacationApprovals = services.AddHttpClient<Workforce.Core.Absences.IVacationApprovalGateway, TimeEntries.BcVacationApprovalGateway>(http =>
        {
            http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        vacationApprovals.AddServiceToken(ServiceNames.BcIntegration);
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental
        vacationApprovals.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        // Register the privileges of this API with Access (only if Access is configured).
        if (configuration["Access:BaseUrl"] is { Length: > 0 })
        {
            services.AddCatalogRegistration(
                configuration, AbsencePrivileges.AppKey,
                [.. AbsencePrivileges.Catalog.Concat(CertificatePrivileges.Catalog).Concat(Workforce.Core.Employees.EmployeePrivileges.Catalog).Concat(Workforce.Core.Unavailability.UnavailabilityPrivileges.Catalog).Concat(Workforce.Core.Rosters.RosterPrivileges.Catalog).Concat(Workforce.Core.WorkingTime.WorkingTimePrivileges.Catalog).Concat(Workforce.Core.TimeEntries.TimeEntryPrivileges.Catalog).Select(p => new CatalogPrivilege(p.Key, p.Scopable, p.Description))]);
        }

        // Copies and results: subscriptions "workforce" on the topics (purpose: employee/store copies, approvers, BC sync status, erasure).
        services.AddMessageHandler<WorkforceDbContext, EmployeeChanged, EmployeeChangedHandler>(Subscription<EmployeeChanged>());
        services.AddMessageHandler<WorkforceDbContext, EmployeeLeft, EmployeeLeftHandler>(Subscription<EmployeeLeft>());
        services.AddMessageHandler<WorkforceDbContext, StoreChanged, StoreChangedHandler>(Subscription<StoreChanged>());
        services.AddMessageHandler<WorkforceDbContext, EmployeeDataErasureRequested, EmployeeDataErasureRequestedHandler>(Subscription<EmployeeDataErasureRequested>());
        services.AddMessageHandler<WorkforceDbContext, ResponsibilitiesChanged, ResponsibilitiesChangedHandler>(Subscription<ResponsibilitiesChanged>());
        services.AddMessageHandler<WorkforceDbContext, BcSyncSucceeded, BcSyncSucceededHandler>(Subscription<BcSyncSucceeded>());
        services.AddMessageHandler<WorkforceDbContext, BcSyncFailed, BcSyncFailedHandler>(Subscription<BcSyncFailed>());
        services.AddMessageHandler<WorkforceDbContext, PermissionsChanged, PermissionsChangedConsumer>(
            MessageSource.Subscription(MessagingNames.For(typeof(PermissionsChanged)), "workforce"));
        return services;
    }

    /// <summary>
    /// ClamAV (clamd) checks every upload. Required outside Development/Testing, where without a host the placeholder accepts everything.
    /// </summary>
    private static void AddMalwareScanner(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var scannerOptions = configuration.GetSection(ClamAvOptions.Section).Get<ClamAvOptions>() ?? new ClamAvOptions();
        if (string.IsNullOrWhiteSpace(scannerOptions.Host))
        {
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException(
                    $"{ClamAvOptions.Section}:Host is not configured (clamd, reachable only for this service); certificates are not accepted without a malware scan.");
            }

            services.AddSingleton<IMalwareScanner, PassThroughMalwareScanner>();
            return;
        }

        if (scannerOptions.Port is < 1 or > 65535 || scannerOptions.TimeoutSeconds < 1)
        {
            throw new InvalidOperationException($"{ClamAvOptions.Section}: Port or TimeoutSeconds is invalid.");
        }

        services.AddSingleton(scannerOptions);
        services.AddSingleton<ClamAvScanner>();
        services.AddSingleton<IMalwareScanner>(sp => sp.GetRequiredService<ClamAvScanner>());
        services.AddHealthChecks().AddCheck<ClamAvHealthCheck>("malware-scanner");
    }

    private static MessageSource Subscription<TMessage>() => MessageSource.Subscription(MessagingNames.For(typeof(TMessage)), "workforce");

    /// <summary>Applies the migrations in Development/Testing, or in any environment with <c>--migrate</c> (then <c>true</c>: the program ends, see <see cref="DatabaseInitializer"/>).</summary>
    public static Task<bool> MigrateWorkforceDatabaseAsync(this IServiceProvider services, IHostEnvironment environment, string[] args) =>
        DatabaseInitializer.MigrateOrExitAsync<WorkforceDbContext>(services, environment, args);
}
