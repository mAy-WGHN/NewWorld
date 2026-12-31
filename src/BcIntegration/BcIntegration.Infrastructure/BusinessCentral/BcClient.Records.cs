using System.Text.Json.Nodes;
using BcIntegration.Core.Errors;
using BcIntegration.Core.MasterData;
using BcIntegration.Core.Roster;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Master data and roster pages of the extension "WGHN Inventur API" (from version 1.4.0.0), read only.</summary>
public sealed partial class BcClient : IBcRecordSource, IBcRosterSource
{
    public async Task<IReadOnlyList<BcRecord>> GetRecordsAsync(BcRecordKind kind, DateTimeOffset? since, CancellationToken cancellationToken)
    {
        var (entitySet, key) = kind switch
        {
            BcRecordKind.WorkRegion => ("workRegions", "code"),
            BcRecordKind.WorkLocation => ("workLocations", "code"),
            BcRecordKind.EmployeeCard => ("employeeCards", "no"),
            BcRecordKind.EmployeeWorkLocation => ("employeeWorkLocations", "employeeNo"),
            BcRecordKind.CashierCard => ("cashierCards", "staffId"),
            BcRecordKind.CashierStore => ("cashierStores", "staffId"),
            BcRecordKind.WorkRole => ("workRoles", "code"),
            BcRecordKind.WorkShift => ("workShifts", "code"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var path = ExtensionPath(_options.ExtensionPagesPath + entitySet, "ExtensionPagesPath");
        var rows = since is { } changedAfter
            ? await GetAllFilteredAsync<JsonObject>(path, $"lastModifiedDateTime gt {changedAfter.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}", BcPriority.Normal, cancellationToken)
            : await FollowAsync<JsonObject>(new Uri(path, UriKind.RelativeOrAbsolute), BcPriority.Normal, cancellationToken);
        return [.. rows.Select(row =>
        {
            row.Remove("@odata.etag");
            try
            {
                return row["id"]?.GetValue<Guid>() is { } id && Blank(row[key]?.GetValue<string>()) is { } number && row["lastModifiedDateTime"]?.GetValue<DateTimeOffset>() is { } modified
                    ? new BcRecord(kind, id, number, null, row.ToJsonString(), modified)
                    : throw new BcTechnicalFailureException("BcInvalidResponse");
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException)
            {
                throw new BcTechnicalFailureException("BcInvalidResponse");
            }
        })];
    }

    public async Task<IReadOnlyList<BcRosterRecord>> GetEntriesAsync(IReadOnlyList<string> workLocations, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        return await GetRosterAsync("workLocation", workLocations, from, to, cancellationToken);
    }

    public async Task<IReadOnlyList<BcRosterRecord>> GetEntriesOfPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        // In parts, so the address of a request does not get too long.
        List<BcRosterRecord> entries = [];
        foreach (var part in personnelNumbers.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(30))
        {
            entries.AddRange(await GetRosterAsync("employeeNo", part, from, to, cancellationToken));
        }

        return entries;
    }

    private async Task<IReadOnlyList<BcRosterRecord>> GetRosterAsync(string field, IReadOnlyList<string> values, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var any = string.Join(" or ", values.Select(v => $"{field} eq {ODataString(v)}"));
        return await GetAllFilteredAsync<BcRosterRecord>(
            ExtensionPath(_options.ExtensionPagesPath + "rosterEntries", "ExtensionPagesPath"),
            $"({any}) and scheduleDate ge {from:yyyy-MM-dd} and scheduleDate le {to:yyyy-MM-dd}", BcPriority.Normal, cancellationToken);
    }
}
