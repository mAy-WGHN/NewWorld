using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Persistence;
using Shared.Infrastructure.Diagnostics;

namespace Portal.Infrastructure.CashRegisters;

/// <summary>
/// Every quarter of an hour: sends the daily reminder for cash registers that are not sealed (<see cref="CashRegisterReminderService"/>). With several
/// instances one round runs on one instance only (<see cref="IDistributedLock"/>); a day is reminded once. Logs counts and the type of an error only.
/// </summary>
public sealed partial class CashRegisterReminderBackgroundService(IServiceScopeFactory scopes, IDistributedLock locks, TimeProvider time, ILogger<CashRegisterReminderBackgroundService> logger) : PeriodicService(scopes, time, logger, locks)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);
    internal const string LockName = "portal.cash-register-reminders";

    protected override string Work => "Cash register reminders";

    protected override TimeSpan Period => Interval;

    protected override string? Lock => LockName;

    protected override async Task RunRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var sent = await services.GetRequiredService<CashRegisterReminderService>().RunAutomaticAsync(cancellationToken);
        if (sent > 0)
        {
            LogRound(sent);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Cash register reminders: {Count} notifications sent")]
    private partial void LogRound(int count);
}
