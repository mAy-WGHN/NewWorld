using Shared.Infrastructure.Persistence;
using Access.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Diagnostics;

namespace Access.Infrastructure.Publishing;

/// <summary>Periodic recalculation, so time-limited assignments and exit dates take effect on time.</summary>
public sealed partial class RecalculationService(
    IServiceScopeFactory scopes,
    TimeProvider time,
    AccessOptions options,
    ILogger<RecalculationService> logger) : PeriodicService(scopes, time, logger)
{
    protected override string Work => "Recalculation";

    protected override TimeSpan Period => options.RecalculationInterval;

    protected override bool RunsAtStart => true;

    protected override LogLevel FailureLevel => LogLevel.Warning;

    protected override async Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var result = await services.GetRequiredService<RecalculationRunner>().RunAsync(null, cancellationToken);
        if (result.Permissions.Count + result.Responsibilities.Count > 0)
        {
            LogPublished(result.Permissions.Count, result.Responsibilities.Count);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Published {Permissions} permission and {Responsibilities} responsibility changes")]
    private partial void LogPublished(int permissions, int responsibilities);
}
