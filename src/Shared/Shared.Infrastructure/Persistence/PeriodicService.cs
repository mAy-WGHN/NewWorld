using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Diagnostics;

namespace Shared.Infrastructure.Persistence;

/// <summary>
/// Work that runs at an interval: each round in its own scope, with a lock name only on one instance at a time (<see cref="IDistributedLock"/>),
/// and an error ends the round but never the service. Logs the name of the work and the type of an error only.
/// </summary>
public abstract partial class PeriodicService(IServiceScopeFactory scopes, TimeProvider time, ILogger logger, IDistributedLock? locks = null) : BackgroundService
{
    /// <summary>The clock the interval runs on, for rounds that need the time themselves.</summary>
    protected TimeProvider Time => time;

    /// <summary>How the log calls the work.</summary>
    protected abstract string Work { get; }

    protected abstract TimeSpan Period { get; }

    /// <summary>With a name, a round is skipped while another instance holds the lock.</summary>
    protected virtual string? Lock => null;

    /// <summary>Whether the first round runs at once or after the first interval.</summary>
    protected virtual bool RunsAtStart => false;

    protected virtual LogLevel FailureLevel => LogLevel.Error;

    protected abstract Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken);

    /// <summary>One round, as the interval would run it.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            IAsyncDisposable? held = null;
            if (Lock is { } name)
            {
                held = await (locks ?? throw new InvalidOperationException("A lock name needs a lock.")).TryAcquireAsync(name, cancellationToken);
                if (held is null)
                {
                    LogSkipped(logger, Work);
                    return;
                }
            }

            await using (held)
            {
                await using var scope = scopes.CreateAsyncScope();
                await RunRoundAsync(scope.ServiceProvider, cancellationToken);
            }
        }
#pragma warning disable CA1031 // the next round starts from the same state
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            if (logger.IsEnabled(FailureLevel))
            {
                var error = ExceptionDetails.Describe(ex);
                LogFailed(logger, FailureLevel, Work, error);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        if (RunsAtStart)
        {
            await RunOnceAsync(stoppingToken);
        }

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Work}: another instance is running it, round skipped")]
    private static partial void LogSkipped(ILogger logger, string work);

    [LoggerMessage(Message = "{Work} failed ({ErrorType})")]
    private static partial void LogFailed(ILogger logger, LogLevel level, string work, string errorType);
}
