using Shared.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Diagnostics;

namespace Notifications.Infrastructure.Delivery;

public sealed partial class NotificationCleanupService(
    IServiceScopeFactory scopes, TimeProvider time, NotificationOptions options, ILogger<NotificationCleanupService> logger) : PeriodicService(scopes, time, logger)
{
    protected override string Work => "Retention run";

    protected override TimeSpan Period => options.CleanupInterval;

    protected override bool RunsAtStart => true;

    protected override LogLevel FailureLevel => LogLevel.Warning;

    protected override async Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var removed = await services.GetRequiredService<NotificationCleaner>().CleanAsync(cancellationToken);
        if (removed > 0)
        {
            LogRemoved(removed);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention removed {Count} rows")]
    private partial void LogRemoved(int count);
}
