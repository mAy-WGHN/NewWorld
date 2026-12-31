using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Workforce.Core.Employees;
using Workforce.Core.Rosters;

namespace Workforce.Infrastructure.TimeEntries;

/// <summary>Cards from BC Integration. Needs the service role <c>BcIntegration.Cards.Read</c>.</summary>
public sealed class BcCardGateway(HttpClient http) : IBcCardGateway
{
    public Task<BcLookup<BcPersonCard>> GetAsync(string personnelNumber, CancellationToken cancellationToken) =>
        BcLookupClient.GetAsync<BcPersonCard>(http, $"/internal/employees/{Uri.EscapeDataString(personnelNumber)}/card", cancellationToken);
}

/// <summary>Rosters from BC Integration. Needs the service role <c>BcIntegration.Roster.Read</c>.</summary>
public sealed class BcRosterGateway(HttpClient http) : IRosterGateway
{
    public Task<BcLookup<IReadOnlyList<RosterEntry>>> GetAsync(string storeNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        BcLookupClient.GetAsync<IReadOnlyList<RosterEntry>>(
            http, string.Create(CultureInfo.InvariantCulture, $"/internal/stores/{Uri.EscapeDataString(storeNumber)}/roster?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"), cancellationToken);

    public Task<BcLookup<IReadOnlyList<RosterEntry>>> GetForPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        BcLookupClient.ReadAsync<IReadOnlyList<RosterEntry>>(() => http.PostAsJsonAsync("/internal/roster/people", new { personnelNumbers, from, to }, cancellationToken), cancellationToken);
}

internal static class BcLookupClient
{
    public static Task<BcLookup<T>> GetAsync<T>(HttpClient http, string path, CancellationToken cancellationToken) =>
        ReadAsync<T>(() => http.GetAsync(path, cancellationToken), cancellationToken);

    public static async Task<BcLookup<T>> ReadAsync<T>(Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await send();
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // Only a titled 404 is the answer "unknown"; a bare one means the endpoint is missing (older version).
                return (await response.Content.ReadFromJsonAsync<Problem>(cancellationToken))?.Title is "UnknownPerson" or "UnknownStore"
                    ? new BcLookup<T>.Unknown()
                    : new BcLookup<T>.Unavailable();
            }

            return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<T>(cancellationToken) is { } value
                ? new BcLookup<T>.Found(value)
                : new BcLookup<T>.Unavailable();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
                                       || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new BcLookup<T>.Unavailable();
        }
    }

    private sealed record Problem(string? Title);
}
