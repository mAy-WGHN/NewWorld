using System.Net;
using System.Net.Http.Json;
using Workforce.Core.TimeEntries;

namespace Workforce.Infrastructure.TimeEntries;

/// <summary>BC Integration client: <c>GET /internal/employees/{personnelNumber}/time-entries?month=</c>. Needs the service role <c>BcIntegration.TimeEntries.Read</c>.</summary>
public sealed class BcTimeEntryGateway(HttpClient http) : ITimeEntryGateway
{
    public async Task<TimeEntryResult> GetMonthAsync(string personnelNumber, string month, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(
                $"/internal/employees/{Uri.EscapeDataString(personnelNumber)}/time-entries?month={Uri.EscapeDataString(month)}", cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new TimeEntryResult.UnknownPerson();
            }

            if (!response.IsSuccessStatusCode)
            {
                return new TimeEntryResult.Unavailable(); // 503 = BC unreachable; anything else is a configuration problem. Never forward details.
            }

            var answer = await response.Content.ReadFromJsonAsync<Response>(cancellationToken);
            return answer is null ? new TimeEntryResult.Unavailable() : new TimeEntryResult.Found(answer.Entries);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
                                       || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new TimeEntryResult.Unavailable();
        }
    }

    private sealed record Response(string PersonnelNumber, string Month, IReadOnlyList<TimeEntryLine> Entries);
}
