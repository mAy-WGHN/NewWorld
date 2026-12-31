using BcIntegration.Core.MasterData;

namespace BcIntegration.Core.Roster;

/// <summary>Roster entry as BC has it. <c>Confirmed</c>, <c>InSchedule</c> and <c>Unavailable</c> do not depend on the language of the BC session.</summary>
public sealed record BcRosterRecord(
    string EmployeeNo,
    string? EmployeeName,
    DateOnly ScheduleDate,
    string WorkLocation,
    string? WorkRole,
    decimal NoOfHours,
    TimeOnly? FromTime,
    TimeOnly? ToTime,
    bool AfterMidnight,
    bool TestEntry,
    bool Confirmed,
    bool InSchedule,
    bool Unavailable);

public interface IBcRosterSource
{
    Task<IReadOnlyList<BcRosterRecord>> GetEntriesAsync(IReadOnlyList<string> workLocations, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The entries of these people in all work locations.</summary>
    Task<IReadOnlyList<BcRosterRecord>> GetEntriesOfPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>A shift, or only "unavailable" on that day: then without times, role and reason.</summary>
public sealed record RosterEntry(
    string PersonnelNumber, string Name, DateOnly Date, bool Unavailable, TimeOnly? Start, TimeOnly? End, bool EndsNextDay, decimal Hours, string? WorkRole, string? WorkLocation, string? WorkLocationName = null);

/// <summary>The released roster of a store, read live from BC and never stored.</summary>
public sealed class BcRosterReader(IBcRosterSource source, IBcRecordStore records)
{
    /// <returns><c>null</c> if no work location in BC belongs to the store.</returns>
    public async Task<IReadOnlyList<RosterEntry>?> GetAsync(string storeNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var all = await LocationsAsync(cancellationToken);
        var locations = all.Where(l => BcText.Same(l.StoreNo, storeNumber)).Select(l => l.Code).ToList();
        if (locations.Count == 0)
        {
            return null;
        }

        return await ReleasedAsync(await source.GetEntriesAsync(locations, from, to, cancellationToken), all, from, to, cancellationToken);
    }

    /// <summary>The shifts of these people in all stores, for a mixed roster.</summary>
    public async Task<IReadOnlyList<RosterEntry>> GetForPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        personnelNumbers.Count == 0
            ? []
            : await ReleasedAsync(await source.GetEntriesOfPeopleAsync(personnelNumbers, from, to, cancellationToken), await LocationsAsync(cancellationToken), from, to, cancellationToken);

    private async Task<IReadOnlyList<WorkLocationData>> LocationsAsync(CancellationToken cancellationToken) =>
        [.. (await records.GetAsync(BcRecordKind.WorkLocation, cancellationToken)).Select(r => r.Read<WorkLocationData>())];

    private async Task<IReadOnlyList<RosterEntry>> ReleasedAsync(
        IReadOnlyList<BcRosterRecord> entries, IReadOnlyList<WorkLocationData> locations, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var names = locations.ToDictionary(l => l.Code, l => BcText.Blank(l.Description), StringComparer.OrdinalIgnoreCase);
        var roles = (await records.GetAsync(BcRecordKind.WorkRole, cancellationToken))
            .Select(r => r.Read<CodeNameData>()).ToDictionary(r => r.Code, r => BcText.Blank(r.Description), StringComparer.OrdinalIgnoreCase);
        var released = entries.Where(e => e.Confirmed && !e.TestEntry && e.ScheduleDate >= from && e.ScheduleDate <= to).ToList();
        var shifts = released.Where(e => e.InSchedule && !e.Unavailable).Select(e => new RosterEntry(
            e.EmployeeNo, NameOf(e), e.ScheduleDate, Unavailable: false, e.FromTime, e.ToTime, e.AfterMidnight, e.NoOfHours,
            BcText.Blank(e.WorkRole) is { } role ? roles.GetValueOrDefault(role) ?? role : null, e.WorkLocation, names.GetValueOrDefault(e.WorkLocation)));
        var absences = released.Where(e => e.Unavailable).DistinctBy(e => (e.EmployeeNo.ToUpperInvariant(), e.ScheduleDate)).Select(e => new RosterEntry(
            e.EmployeeNo, NameOf(e), e.ScheduleDate, Unavailable: true, null, null, false, 0, null, null));
        return [.. shifts.Concat(absences).OrderBy(e => e.Date).ThenBy(e => e.Name, StringComparer.CurrentCulture).ThenBy(e => e.Start)];
    }

    private static string NameOf(BcRosterRecord entry) => BcText.Blank(entry.EmployeeName) ?? entry.EmployeeNo;
}
