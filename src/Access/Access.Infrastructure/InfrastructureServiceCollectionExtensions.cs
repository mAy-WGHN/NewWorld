using Shared.Infrastructure.Audit;
using Access.Core;
using Access.Core.Login;
using Access.Core.Messaging;
using Access.Core.Publishing;
using Access.Core.StepUp;
using Access.Infrastructure.Acl;
using Access.Infrastructure.Login;
using Access.Infrastructure.Messaging;
using Access.Infrastructure.People;
using Access.Infrastructure.Publishing;
using Access.Infrastructure.StepUp;
using BcIntegration.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Authorization;
using Shared.Infrastructure.Authorization;
using Shared.Infrastructure.Messaging;
using Shared.Infrastructure.Persistence;
using Shared.Messaging;

namespace Access.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Connection string name of this service's database (provided by Aspire / user secrets, never in appsettings).</summary>
    public const string ConnectionName = "access";

    public static IServiceCollection AddAccessInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException($"ConnectionStrings:{ConnectionName} is not configured.");

        services.AddAudit<AccessAuditPersonLookup>(AuditExclusions.Configure);
        services.AddDbContext<AccessDbContext>((sp, options) => AccessDbContext.Configure(options, connectionString).UseAudit(sp));
        services.AddHealthChecks().AddDbContextCheck<AccessDbContext>("database");

        services.AddMessaging<AccessDbContext>(configuration, environment);
        services.AddPermissionCachePersistence<AccessDbContext>();

        var options = configuration.GetSection(AccessOptions.ConfigurationSection).Get<AccessOptions>() ?? new AccessOptions();
        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IEventPublisher, OutboxEventPublisher>();
        services.AddScoped<IAclReader, EfAclReader>();
        services.AddScoped<IPublicationStore, EfPublicationStore>();
        services.AddScoped<Recalculator>();
        services.AddScoped<RecalculationRunner>();
        services.AddScoped<AclAdministration>();
        services.AddScoped<RoleDefinitionService>();
        services.AddAccessLogin(configuration, environment);
        services.AddAccessStepUp(configuration);
        services.AddHostedService<AccessBootstrap>();
        services.AddHostedService<RecalculationService>();

        // Copies from BC Integration: one subscription "access" per topic (purpose: permissions and responsibilities).
        services.AddMessageHandler<AccessDbContext, EmployeeChanged, EmployeeChangedHandler>(Subscription<EmployeeChanged>());
        services.AddMessageHandler<AccessDbContext, EmployeeHired, EmployeeHiredHandler>(Subscription<EmployeeHired>());
        services.AddMessageHandler<AccessDbContext, EmployeeLeft, EmployeeLeftHandler>(Subscription<EmployeeLeft>());
        services.AddMessageHandler<AccessDbContext, StoreChanged, StoreChangedHandler>(Subscription<StoreChanged>());
        services.AddMessageHandler<AccessDbContext, EmployeeDataErasureRequested, EmployeeDataErasureRequestedHandler>(Subscription<EmployeeDataErasureRequested>());
        return services;
    }

    public const string SubscriptionName = "access";

    /// <summary>Login with personnel number + BC PIN (decision 13): BC check via BC Integration, offline fallback, tokens, sessions.</summary>
    private static IServiceCollection AddAccessLogin(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var login = configuration.GetSection(LoginOptions.ConfigurationSection).Get<LoginOptions>() ?? new LoginOptions();
        var jwt = configuration.GetSection(JwtOptions.ConfigurationSection).Get<JwtOptions>() ?? new JwtOptions();
        var local = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        services.AddSingleton(login);
        services.AddSingleton(jwt);
        services.AddSingleton(new PinHasher(login.PinHashIterations));
        services.AddSingleton(new PinProtector(login.PinEncryptionKey));
        services.AddSingleton(sp => new LoginThrottle(
            sp.GetRequiredService<TimeProvider>(), new LoginThrottleOptions { MaxFailures = login.MaxFailuresPerAccount, Window = login.LockWindow }));
        services.AddSingleton(sp => new AccessTokenIssuer(
            jwt, login, sp.GetRequiredService<TimeProvider>(), allowEphemeralKey: local, sp.GetRequiredService<ILogger<AccessTokenIssuer>>()));

        services.AddSingleton<ILoginAudit, LoggingLoginAudit>();
        services.AddScoped<IPersonDirectory, EfPersonDirectory>();
        services.AddScoped<ICredentialStore, EfCredentialStore>();
        services.AddScoped<IRefreshTokenStore, EfRefreshTokenStore>();
        services.AddScoped(sp => new LoginService(
            sp.GetRequiredService<IPersonDirectory>(), sp.GetRequiredService<IBcLoginGateway>(), sp.GetRequiredService<ICredentialStore>(),
            sp.GetRequiredService<PinHasher>(), sp.GetRequiredService<PinProtector>(), sp.GetRequiredService<LoginThrottle>(),
            sp.GetRequiredService<TimeProvider>(), login, sp.GetRequiredService<AccessOptions>().Zone, sp.GetRequiredService<ILoginAudit>()));
        services.AddScoped(sp => new SessionService(
            sp.GetRequiredService<IRefreshTokenStore>(), sp.GetRequiredService<IPersonDirectory>(), sp.GetRequiredService<TimeProvider>(),
            login, sp.GetRequiredService<AccessOptions>().Zone, sp.GetRequiredService<ILoginAudit>()));

        // The PIN is checked through BC Integration (the only BC access); the call carries a token signed with this service's key.
        // BC counts wrong PINs: the check is never repeated on its own.
        var pinCheck = services.AddHttpClient<IBcLoginGateway, BcLoginGateway>((sp, http) =>
        {
            http.BaseAddress = new Uri(configuration["BcIntegration:BaseUrl"] ?? "http://bc-integration-api");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        pinCheck.AddServiceToken(ServiceNames.BcIntegration);
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental
        pinCheck.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        return services;
    }

    /// <summary>
    /// Second factor with Microsoft Entra (<c>Access:StepUp</c>). The link administration is always there; the sign-in needs the settings, which
    /// are checked at start when <c>Enabled</c> (a missing setting stops the start, naming the setting but never a value).
    /// </summary>
    private static IServiceCollection AddAccessStepUp(this IServiceCollection services, IConfiguration configuration)
    {
        var stepUp = configuration.GetSection(StepUpOptions.ConfigurationSection).Get<StepUpOptions>() ?? new StepUpOptions();
        if (stepUp.Problems() is { Count: > 0 } problems)
        {
            throw new InvalidOperationException($"{StepUpOptions.ConfigurationSection} is enabled but incomplete: {string.Join(", ", problems)}.");
        }

        services.AddSingleton(stepUp);
        services.AddHttpClient(EntraOidcClient.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<EntraOidcClient>();
        services.AddSingleton<EntraIdTokenValidator>();
        services.AddScoped<StepUpService>();
        services.AddScoped<EntraLinkAdministration>();
        return services;
    }

    private static MessageSource Subscription<TMessage>() => MessageSource.Subscription(MessagingNames.For(typeof(TMessage)), SubscriptionName);

    /// <summary>Applies the migrations in Development/Testing, or in any environment with <c>--migrate</c> (then <c>true</c>: the program ends, see <see cref="DatabaseInitializer"/>).</summary>
    public static Task<bool> MigrateAccessDatabaseAsync(this IServiceProvider services, IHostEnvironment environment, string[] args) =>
        DatabaseInitializer.MigrateOrExitAsync<AccessDbContext>(services, environment, args);
}
