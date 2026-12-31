using BcIntegration.Core.Errors;
using BcIntegration.Core.MasterData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Infrastructure.Persistence;
using Shared.Infrastructure.Diagnostics;

namespace BcIntegration.Infrastructure.MasterData;

/// <summary>
/// Compares master data with BC at the configured interval. A BC webhook can later call the same
/// <see cref="MasterDataSynchronizer"/>. With several replicas one round runs on one instance only (<see cref="IDistributedLock"/>).
/// </summary>
public sealed partial class MasterDataSyncService(
    IServiceScopeFactory scopes,
    IDistributedLock locks,
    TimeProvider time,
    IOptions<MasterDataSyncOptions> options,
    ILogger<MasterDataSyncService> logger) : PeriodicService(scopes, time, logger, locks)
{
    internal const string LockName = "bcintegration.master-data-sync";

    protected override string Work => "Master data sync";

    protected override TimeSpan Period => options.Value.Interval;

    protected override string? Lock => LockName;

    protected override bool RunsAtStart => true;

    protected override LogLevel FailureLevel => LogLevel.Warning;

    protected override async Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            var result = await services.GetRequiredService<MasterDataSynchronizer>().SyncAsync(cancellationToken);
            LogCompleted(result.StoresChanged, result.EmployeesChanged, result.Hired, result.Left);
            if (result.Conflicts > 0)
            {
                LogConflicts(result.Conflicts);
            }
        }
        catch (BcTransientFailureException ex)
        {
            LogFailed("transient", ex.Reason);
        }
        catch (BcTechnicalFailureException ex)
        {
            LogFailed("technical", ex.Reason);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Master data sync: {Stores} stores, {Employees} employees changed, {Hired} hired, {Left} left")]
    private partial void LogCompleted(int stores, int employees, int hired, int left);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Master data sync: {Count} employees skipped, their personnel number belongs to somebody with another name")]
    private partial void LogConflicts(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Master data sync failed ({Kind}): {Reason}")]
    private partial void LogFailed(string kind, string reason);
}
