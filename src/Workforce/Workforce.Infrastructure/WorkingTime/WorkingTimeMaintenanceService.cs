using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Persistence;
using Workforce.Core.WorkingTime;
using Workforce.Infrastructure.Absences;
using Shared.Infrastructure.Diagnostics;

namespace Workforce.Infrastructure.WorkingTime;

/// <summary>
/// Background work around the working time account: the reminder to HR, the day after somebody has left, that a balance is still to be paid out.
/// Runs at an interval (not at start) and is safe to repeat: every person is looked at once and the notification is idempotent.
/// With several instances one round runs on one instance only (<see cref="IDistributedLock"/>); the others skip it. Logs counts and the type of an
/// error only, never content.
/// </summary>
public sealed partial class WorkingTimeMaintenanceService(
    IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<WorkingTimeMaintenanceService> logger) : PeriodicService(scopes, time, logger, locks)
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal const string LockName = "workforce.working-time-maintenance";

    protected override string Work => "Working time maintenance";

    protected override TimeSpan Period => Interval;

    protected override string? Lock => LockName;

    protected override async Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var service = services.GetRequiredService<WorkingTimeService>();
        var uow = services.GetRequiredService<WorkforceUnitOfWork>();
        var reminders = await uow.RunAsync(() => service.RemindPayoutAfterExitAsync(cancellationToken), _ => true, cancellationToken);
        LogRound(reminders);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Working time: {Reminders} payout reminders created")]
    private partial void LogRound(int reminders);
}
