using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Authorization;

namespace Shared.Infrastructure.Authorization;

/// <summary>A privilege an application brings: <c>resource:action</c>; scopable = can be restricted to stores; with a description for people.</summary>
public sealed record CatalogPrivilege(string Key, bool Scopable, string Description = "");

public enum RegistrationResult
{
    Unknown = 0,
    Registered = 1,

    /// <summary>Access not reachable or not ready: try again later.</summary>
    Retry = 2,

    /// <summary>Access refused the catalogue (key owned by another application, malformed): retrying cannot help.</summary>
    Rejected = 3,
}

/// <summary>
/// Registers the application's privileges with Access (service-to-service, service role <c>Access.Catalog.Register</c>) at start and keeps
/// trying until Access answers, so every service starts without Access (last known state). Only privileges that are registered
/// take effect in the ACL. Logs status and key counts, never content.
/// </summary>
public sealed partial class CatalogRegistrationService : BackgroundService
{
    private readonly HttpClient _http;
    private readonly string _appKey;
    private readonly Func<CancellationToken, Task<IReadOnlyList<CatalogPrivilege>>> _privileges;
    private readonly TimeProvider _time;
    private readonly TimeSpan _retryInterval;
    private readonly ILogger<CatalogRegistrationService> _logger;

    /// <summary>With a fixed list of privileges.</summary>
    public CatalogRegistrationService(HttpClient http, string appKey, IReadOnlyList<CatalogPrivilege> privileges, TimeProvider time, TimeSpan retryInterval, ILogger<CatalogRegistrationService> logger)
        : this(http, appKey, _ => Task.FromResult(privileges), time, retryInterval, logger)
    {
    }

    /// <summary>With a list that is read when registering (for privileges that come from data, such as one per segment); <see cref="RegisterOnceAsync"/> can be called again when the data changed.</summary>
    public CatalogRegistrationService(
        HttpClient http, string appKey, Func<CancellationToken, Task<IReadOnlyList<CatalogPrivilege>>> privileges, TimeProvider time, TimeSpan retryInterval, ILogger<CatalogRegistrationService> logger)
    {
        _http = http;
        _appKey = appKey;
        _privileges = privileges;
        _time = time;
        _retryInterval = retryInterval;
        _logger = logger;
    }

    public async Task<RegistrationResult> RegisterOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var privileges = await _privileges(cancellationToken);
            using var response = await _http.PutAsJsonAsync(
                $"/internal/apps/{_appKey}/catalog",
                new { privileges = privileges.Select(p => new { key = p.Key, scopable = p.Scopable, description = p.Description }) },
                cancellationToken);
            return response.StatusCode switch
            {
                HttpStatusCode.NoContent or HttpStatusCode.OK => RegistrationResult.Registered,
                HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity => RegistrationResult.Rejected,
                _ => RegistrationResult.Retry,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or DbException || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return RegistrationResult.Retry;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_retryInterval, _time);
        do
        {
            switch (await RegisterOnceAsync(stoppingToken))
            {
                case RegistrationResult.Registered:
                    LogRegistered(_appKey);
                    return;
                case RegistrationResult.Rejected:
                    LogRejected(_appKey);
                    return;
                default:
                    LogRetry(_appKey);
                    break;
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Catalogue of {AppKey} registered with Access")]
    private partial void LogRegistered(string appKey);

    [LoggerMessage(Level = LogLevel.Error, Message = "Access refused the catalogue of {AppKey}; not retrying")]
    private partial void LogRejected(string appKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Catalogue of {AppKey} not registered yet, will retry")]
    private partial void LogRetry(string appKey);
}

public static class CatalogRegistrationExtensions
{
    /// <summary>
    /// Registers <paramref name="privileges"/> of <paramref name="appKey"/> with Access in the background. The call carries a token signed with
    /// this service's key (<c>ServiceAuth</c> section); Access must grant it the role <c>Access.Catalog.Register</c>. Configuration: <c>Access:BaseUrl</c>.
    /// </summary>
    public static IServiceCollection AddCatalogRegistration(
        this IServiceCollection services, IConfiguration configuration, string appKey, IReadOnlyList<CatalogPrivilege> privileges)
    {
        return services.AddCatalogRegistration(configuration, appKey, (_, _) => Task.FromResult(privileges));
    }

    /// <summary>
    /// Like the overload with a list, but the privileges are read when registering (<paramref name="privileges"/> gets the services): for privileges that come
    /// from data. The service is also available as <see cref="CatalogRegistrationService"/> to register again when the data changed.
    /// </summary>
    public static IServiceCollection AddCatalogRegistration(
        this IServiceCollection services, IConfiguration configuration, string appKey,
        Func<IServiceProvider, CancellationToken, Task<IReadOnlyList<CatalogPrivilege>>> privileges)
    {
        services.AddServiceIdentity(configuration);
        services.AddHttpClient("access-catalog", http => http.BaseAddress = new Uri(configuration["Access:BaseUrl"] ?? "http://access-api"))
            .AddServiceToken(ServiceNames.Access);
        services.AddSingleton(sp => new CatalogRegistrationService(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("access-catalog"), appKey, ct => privileges(sp, ct), sp.GetRequiredService<TimeProvider>(),
            TimeSpan.FromSeconds(30), sp.GetRequiredService<ILogger<CatalogRegistrationService>>()));
        services.AddHostedService(sp => sp.GetRequiredService<CatalogRegistrationService>());
        return services;
    }
}
