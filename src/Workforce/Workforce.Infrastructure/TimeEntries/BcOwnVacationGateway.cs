using System.Net;
using System.Net.Http.Json;
using Workforce.Core.Absences;

namespace Workforce.Infrastructure.TimeEntries;

/// <summary>BC Integration client of the own vacation. Needs the service role <c>BcIntegration.Vacation.Use</c>.</summary>
public sealed class BcOwnVacationGateway(HttpClient http) : IOwnVacationGateway
{
    public Task<OwnVacationResult> GetAsync(string personnelNumber, CancellationToken cancellationToken) =>
        Send(() => http.GetAsync(Url(personnelNumber), cancellationToken),
            async response => await response.Content.ReadFromJsonAsync<OwnVacation>(cancellationToken) is { } vacation
                ? new OwnVacationResult.Ok(vacation)
                : new OwnVacationResult.Unavailable(),
            cancellationToken);

    public Task<OwnVacationResult> RequestAsync(string personnelNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        Send(() => http.PostAsJsonAsync(Url(personnelNumber), new { from, to }, cancellationToken),
            _ => Task.FromResult<OwnVacationResult>(new OwnVacationResult.Ok()), cancellationToken);

    private static string Url(string personnelNumber) => $"/internal/employees/{Uri.EscapeDataString(personnelNumber)}/vacation";

    private static async Task<OwnVacationResult> Send(
        Func<Task<HttpResponseMessage>> call, Func<HttpResponseMessage, Task<OwnVacationResult>> read, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await call();
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
            {
                var problem = await response.Content.ReadFromJsonAsync<Problem>(cancellationToken);
                return problem?.Title is { Length: > 0 } reason ? new OwnVacationResult.Refused(reason) : new OwnVacationResult.Unavailable();
            }

            return response.IsSuccessStatusCode ? await read(response) : new OwnVacationResult.Unavailable();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
                                       || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new OwnVacationResult.Unavailable();
        }
    }

    private sealed record Problem(string? Title);
}
