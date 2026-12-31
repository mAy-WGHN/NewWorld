using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Workforce.Core.Absences;

namespace Workforce.Infrastructure.TimeEntries;

/// <summary>BC Integration client of the vacation approval. Needs the service role <c>BcIntegration.Vacation.Approve</c>.</summary>
public sealed class BcVacationApprovalGateway(HttpClient http) : IVacationApprovalGateway
{
    public Task<VacationApprovalResult> GetAsync(string? supervisorNumber, DateOnly from, CancellationToken cancellationToken)
    {
        var path = supervisorNumber is null ? "/internal/vacation-approvals" : $"/internal/employees/{Uri.EscapeDataString(supervisorNumber)}/team-vacation-approvals";
        return Send(() => http.GetAsync($"{path}?from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}", cancellationToken),
            async response => await response.Content.ReadFromJsonAsync<List<BcApprovalRequest>>(cancellationToken) is { } requests
                ? new VacationApprovalResult.Ok(requests)
                : new VacationApprovalResult.Unavailable(),
            cancellationToken);
    }

    public Task<VacationApprovalResult> DecideAsync(
        string approverNumber, Guid requestId, string requestedAt, VacationApprovalStep step, bool approve, string? reason, CancellationToken cancellationToken) =>
        Send(() => http.PostAsJsonAsync($"/internal/employees/{Uri.EscapeDataString(approverNumber)}/vacation-decisions",
                new { requestId, requestedAt, step = step.ToString(), approve, reason }, cancellationToken),
            _ => Task.FromResult<VacationApprovalResult>(new VacationApprovalResult.Ok([])), cancellationToken);

    private static async Task<VacationApprovalResult> Send(
        Func<Task<HttpResponseMessage>> call, Func<HttpResponseMessage, Task<VacationApprovalResult>> read, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await call();
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
            {
                var problem = await response.Content.ReadFromJsonAsync<Problem>(cancellationToken);
                return problem?.Title is { Length: > 0 } reason ? new VacationApprovalResult.Refused(reason) : new VacationApprovalResult.Unavailable();
            }

            return response.IsSuccessStatusCode ? await read(response) : new VacationApprovalResult.Unavailable();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
                                       || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new VacationApprovalResult.Unavailable();
        }
    }

    private sealed record Problem(string? Title);
}
