using Access.Core.Login;
using Microsoft.Extensions.Logging;

namespace Access.Infrastructure.Login;

public sealed partial class LoggingLoginAudit(ILogger<LoggingLoginAudit> logger) : ILoginAudit
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Login refused (employee {EmployeeId})")]
    public partial void LoginRefused(Guid? employeeId);

    public void LoginLocked(bool account) => LogLocked(account ? "account" : "client");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Offline login with the stored PIN, BC not reachable (employee {EmployeeId})")]
    public partial void OfflineLogin(Guid employeeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Login not possible, BC not reachable and no usable stored PIN (employee {EmployeeId})")]
    public partial void LoginUnavailable(Guid employeeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refresh token used twice, all sessions ended (employee {EmployeeId})")]
    public partial void RefreshTokenReused(Guid employeeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Login locked after too many attempts ({Limit} limit)")]
    private partial void LogLocked(string limit);
}
