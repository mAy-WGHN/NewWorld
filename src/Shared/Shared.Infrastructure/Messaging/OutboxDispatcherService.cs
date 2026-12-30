using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Diagnostics;

namespace Shared.Infrastructure.Messaging;

/// <summary>Polls the outbox and sends pending messages; also removes expired entries once per cleanup interval.</summary>
public sealed partial class OutboxDispatcherService<TContext>(
    IServiceScopeFactory scopes,
    TimeProvider time,
    MessagingOptions options,
    ILogger<OutboxDispatcherService<TContext>> logger) : BackgroundService where TContext : DbContext
{
    private static readonly TimeSpan BacklogCheckInterval = TimeSpan.FromMinutes(1);
    private DateTimeOffset _nextCleanup = DateTimeOffset.MinValue;
    private DateTimeOffset _nextBacklogCheck = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
#pragma warning disable CA1031 // the loop must survive any failure of one iteration
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                LogIterationFailed(ExceptionDetails.Describe(ex));
            }

            await Task.Delay(options.PollInterval, time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher<TContext>>();
        await dispatcher.DispatchPendingAsync(cancellationToken);
        if (time.GetUtcNow() >= _nextBacklogCheck)
        {
            await dispatcher.ReportBacklogAsync(cancellationToken);
            _nextBacklogCheck = time.GetUtcNow() + BacklogCheckInterval;
        }

        if (time.GetUtcNow() >= _nextCleanup)
        {
            await scope.ServiceProvider.GetRequiredService<MessagingCleaner<TContext>>().CleanAsync(cancellationToken);
            _nextCleanup = time.GetUtcNow() + options.CleanupInterval;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox iteration failed: {ExceptionType}")]
    private partial void LogIterationFailed(string exceptionType);
}
