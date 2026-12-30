using System.Net.Http.Json;
using Access.Core.Login;
using Microsoft.Extensions.Logging;

namespace Access.Infrastructure.Login;

/// <summary>BC Integration client (the only way to BC): asks it to check personnel number and PIN. Needs the service role <c>BcIntegration.Pin.Verify</c>.</summary>
public sealed partial class BcLoginGateway(HttpClient http, ILogger<BcLoginGateway> logger) : IBcLoginGateway
{
    public async Task<BcPinResult> VerifyAsync(string personnelNumber, string pin, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("/internal/employees/verify-pin", new Request(personnelNumber, pin), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // 503: BC unreachable; anything else is a configuration problem (and would otherwise hide behind the offline login).
                var status = (int)response.StatusCode;
                LogRefused(status == 503 ? LogLevel.Warning : LogLevel.Error, status);
                throw new BcLoginUnavailableException(); // never forward details
            }

            var answer = await response.Content.ReadFromJsonAsync<Response>(cancellationToken) ?? throw new BcLoginUnavailableException();
            return new BcPinResult(answer.Authenticated);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or NotSupportedException
                                       || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogFailed(ex.GetType().Name);
            throw new BcLoginUnavailableException();
        }
    }

    [LoggerMessage(Message = "PIN check: BC Integration answered {Status}")]
    private partial void LogRefused(LogLevel level, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "PIN check: BC Integration not reachable ({ErrorType})")]
    private partial void LogFailed(string errorType);

    private sealed record Request(string PersonnelNumber, string Pin);

    private sealed record Response(bool Authenticated, string? EmployeeName);
}
