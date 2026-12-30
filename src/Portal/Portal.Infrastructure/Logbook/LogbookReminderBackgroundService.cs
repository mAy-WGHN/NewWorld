using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Persistence;
using Shared.Infrastructure.Diagnostics;

namespace Portal.Infrastructure.Logbook;

/// <summary>
/// Once an hour: deletes the reports of the Berichtsheft that are past their retention (<see cref="LogbookRetentionService"/>) and sends the automatic reminders of the Berichtsheft (decision 49): the store managers of a store without a handed-in report for the week get a
/// reminder at the points of the settings. With several instances one round runs on one instance only (<see cref="IDistributedLock"/>); a reminder is
/// unique per store, week and point, so a repeated round sends nothing twice. Logs counts and the type of an error only, never content.
/// </summary>
public sealed partial class LogbookReminderBackgroundService(
    IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<LogbookReminderBackgroundService> logger) : PeriodicService(scopes, time, logger, locks)
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "portal.logbook-reminders";

    protected override string Work => "Logbook reminders";

    protected override TimeSpan Period => Interval;

    protected override string? Lock => LockName;

    protected override async Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var sent = await services.GetRequiredService<LogbookReminderService>().RunAutomaticAsync(cancellationToken);
        LogRound(sent);
        var deleted = await services.GetRequiredService<LogbookRetentionService>().RunAsync(cancellationToken);
        if (deleted > 0)
        {
            LogRetention(deleted);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Logbook reminders: {Count} sent")]
    private partial void LogRound(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Logbook retention: {Count} reports deleted")]
    private partial void LogRetention(int count);
}
