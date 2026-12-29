using System.Net;
using System.Net.Http.Json;
using Workforce.Core.TimeEntries;

namespace Workforce.Infrastructure.TimeEntries;

/// <summary>BC Integration client of the time clock. Needs the service role <c>BcIntegration.TimeClock.Use</c>.</summary>
public sealed class BcTimeClockGateway(HttpClient http) : ITimeClockGateway
{
    public Task<ClockResult> GetDayAsync(string personnelNumber, CancellationToken cancellationToken) =>
        Send(() => http.GetAsync(Url(personnelNumber, "time-clock"), cancellationToken),
            async response => await response.Content.ReadFromJsonAsync<ClockDay>(cancellationToken) is { } day ? new ClockResult.Ok(day) : new ClockResult.Unavailable(),
            cancellationToken);

    public Task<ClockResult> StampAsync(string personnelNumber, StampDirection direction, CancellationToken cancellationToken) =>
        Send(() => http.PostAsJsonAsync(Url(personnelNumber, "stamps"), new { direction = direction.ToString() }, cancellationToken), Done, cancellationToken);

    public Task<ClockResult> CommentAsync(string personnelNumber, string comment, CancellationToken cancellationToken) =>
        Send(() => http.PostAsJsonAsync(Url(personnelNumber, "time-comment"), new { comment }, cancellationToken), Done, cancellationToken);

    public async Task<PayMonthResult> GetPayMonthAsync(string personnelNumber, string month, CancellationToken cancellationToken)
    {
        PayMonth? found = null;
        var result = await Send(() => http.GetAsync(Url(personnelNumber, "month-pay") + "?month=" + Uri.EscapeDataString(month), cancellationToken),
            async response =>
            {
                found = await response.Content.ReadFromJsonAsync<PayMonth>(cancellationToken);
                return new ClockResult.Ok();
            },
            cancellationToken);
        return result switch
        {
            ClockResult.Ok when found is not null => new PayMonthResult.Found(found),
            ClockResult.Refused refused => new PayMonthResult.Refused(refused.Reason),
            _ => new PayMonthResult.Unavailable(),
        };
    }

    private static string Url(string personnelNumber, string what) => $"/internal/employees/{Uri.EscapeDataString(personnelNumber)}/{what}";

    private static Task<ClockResult> Done(HttpResponseMessage response) => Task.FromResult<ClockResult>(new ClockResult.Ok());

    private static async Task<ClockResult> Send(
        Func<Task<HttpResponseMessage>> call, Func<HttpResponseMessage, Task<ClockResult>> read, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await call();
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
            {
                var problem = await response.Content.ReadFromJsonAsync<Problem>(cancellationToken);
                return problem?.Title is { Length: > 0 } reason ? new ClockResult.Refused(reason) : new ClockResult.Unavailable();
            }

            return response.IsSuccessStatusCode ? await read(response) : new ClockResult.Unavailable();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
                                       || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new ClockResult.Unavailable();
        }
    }

    private sealed record Problem(string? Title);
}
