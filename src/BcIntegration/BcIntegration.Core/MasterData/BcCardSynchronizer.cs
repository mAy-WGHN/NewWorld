using BcIntegration.Core.Errors;

namespace BcIntegration.Core.MasterData;

/// <summary>
/// Employees to compare with the last published state, when the cards read were changed (for the watermark), and how many cards were skipped because
/// their number belongs to somebody with another name.
/// </summary>
public sealed record BcCardLoad(IReadOnlyList<BcEmployee> Employees, IReadOnlyList<DateTimeOffset> Modified, int Conflicts);

/// <summary>
/// Fetches the employee and cashier cards with regions, work locations, roles and shifts once and keeps them. After that every round asks only for
/// changed cards; once a day (<see cref="MasterDataSyncOptions.FullLoadInterval"/>), or when a new person appears, everything is read
/// again, because only then deletions in BC and changes of the small lists are noticed.
/// Data minimisation: people who had already left before we knew them, blocked cards without an exit date that we do not know, and erased people are not kept.
/// </summary>
public sealed class BcCardSynchronizer(IBcRecordSource source, IBcRecordStore store, IMasterDataStore masterData, TimeProvider time, MasterDataSyncOptions options)
{
    private static readonly BcRecordKind[] Lists = [BcRecordKind.WorkRegion, BcRecordKind.WorkLocation, BcRecordKind.WorkRole, BcRecordKind.WorkShift];

    public async Task<BcCardLoad> LoadAsync(DateTimeOffset? since, CancellationToken cancellationToken)
    {
        var people = await store.GetKnownEmployeesAsync(cancellationToken);
        var known = new KnownPeople(
            people.ToDictionary(k => k.BcSystemId),
            people.Where(k => k.PersonnelNumber is not null).GroupBy(k => k.PersonnelNumber!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase));
        var lastFullLoad = (await masterData.GetWatermarkAsync(MasterDataEntity.CardFullLoad, cancellationToken)).LastModified;
        if (since is not null && lastFullLoad is { } last && time.GetUtcNow() - last < options.FullLoadInterval)
        {
            var changed = await source.GetRecordsAsync(BcRecordKind.EmployeeCard, since, cancellationToken);
            var (kept, conflicts) = Keep(changed, known);
            if (kept.All(r => known.ById.ContainsKey(r.BcSystemId)))
            {
                await store.UpsertAsync(kept, cancellationToken);
                return new BcCardLoad(
                    ToEmployees(kept, await store.GetAsync(BcRecordKind.EmployeeWorkLocation, cancellationToken), await store.GetAsync(BcRecordKind.WorkLocation, cancellationToken)),
                    [.. changed.Select(r => r.LastModified)], conflicts);
            }
        }

        return await LoadAllAsync(known, cancellationToken);
    }

    private async Task<BcCardLoad> LoadAllAsync(KnownPeople known, CancellationToken cancellationToken)
    {
        // Read everything first: a failure in between must not leave half of it.
        var read = new Dictionary<BcRecordKind, IReadOnlyList<BcRecord>>();
        foreach (var kind in Enum.GetValues<BcRecordKind>().Where(k => k != BcRecordKind.Unknown))
        {
            read[kind] = await source.GetRecordsAsync(kind, null, cancellationToken);
        }

        if (read[BcRecordKind.EmployeeCard].Count == 0)
        {
            // Missing permission or wrong company, not a company without employees: never delete what we have because of it.
            throw new BcTechnicalFailureException("BcNoEmployeeCards");
        }

        var (cards, conflicts) = Keep(read[BcRecordKind.EmployeeCard], known);
        var numbers = cards.ToDictionary(c => c.Key, c => c.Key, StringComparer.OrdinalIgnoreCase);
        var cashiers = cards.Select(c => c.Read<EmployeeCardData>()).GroupBy(c => c.CashierId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().No, StringComparer.OrdinalIgnoreCase);
        var links = Own(read[BcRecordKind.EmployeeWorkLocation], numbers);

        await store.ReplaceAsync(BcRecordKind.EmployeeCard, cards, cancellationToken);
        await store.ReplaceAsync(BcRecordKind.EmployeeWorkLocation, links, cancellationToken);
        await store.ReplaceAsync(BcRecordKind.CashierCard, Own(read[BcRecordKind.CashierCard], cashiers), cancellationToken);
        await store.ReplaceAsync(BcRecordKind.CashierStore, Own(read[BcRecordKind.CashierStore], cashiers), cancellationToken);
        foreach (var kind in Lists)
        {
            await store.ReplaceAsync(kind, read[kind], cancellationToken);
        }

        await masterData.SaveWatermarkAsync(MasterDataEntity.CardFullLoad, new SyncWatermark(time.GetUtcNow(), InitialLoadCompleted: true), cancellationToken);
        return new BcCardLoad(ToEmployees(cards, links, read[BcRecordKind.WorkLocation]), [.. read[BcRecordKind.EmployeeCard].Select(r => r.LastModified)], conflicts);
    }

    private sealed record KnownPeople(Dictionary<Guid, KnownEmployee> ById, Dictionary<string, KnownEmployee> ByNumber);

    private (List<BcRecord> Kept, int Conflicts) Keep(IReadOnlyList<BcRecord> cards, KnownPeople known)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var kept = new List<BcRecord>();
        var conflicts = 0;
        foreach (var record in cards)
        {
            var person = known.ById.GetValueOrDefault(record.BcSystemId);
            if (person is { Erased: true })
            {
                continue;
            }

            var card = record.Read<EmployeeCardData>();
            if (person?.PersonnelNumber is null)
            {
                if (known.ByNumber.TryGetValue(record.Key, out var holder) && !BcText.Same(holder.Name, card.Name))
                {
                    conflicts++; // the private data of one person must never appear at another one
                    continue;
                }

                if (BcText.NoDate(card.ExitDate) is { } exit ? exit < today : !card.Active)
                {
                    continue;
                }
            }

            kept.Add(record with { PersonnelNumber = record.Key });
        }

        return (kept, conflicts);
    }

    /// <summary>Only the records of people we keep, with their owner. Key: number in the record, value: personnel number.</summary>
    private static List<BcRecord> Own(IReadOnlyList<BcRecord> records, Dictionary<string, string> owners) =>
        [.. records.Where(r => owners.ContainsKey(r.Key)).Select(r => r with { PersonnelNumber = owners[r.Key] })];

    private static List<BcEmployee> ToEmployees(IReadOnlyList<BcRecord> cards, IReadOnlyList<BcRecord> links, IReadOnlyList<BcRecord> locations)
    {
        var storeNumbers = locations.Select(l => l.Read<WorkLocationData>()).ToDictionary(l => l.Code, l => BcText.Blank(l.StoreNo), StringComparer.OrdinalIgnoreCase);
        var main = links.Select(l => l.Read<EmployeeWorkLocationData>()).Where(l => l.Primary)
            .GroupBy(l => l.EmployeeNo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().WorkLocation, StringComparer.OrdinalIgnoreCase);
        return [.. cards.Select(record =>
        {
            var card = record.Read<EmployeeCardData>();
            var location = main.GetValueOrDefault(card.No) ?? BcText.Blank(card.WorkLocation);
            return new BcEmployee(
                record.BcSystemId, card.No, card.Name, location is null ? null : storeNumbers.GetValueOrDefault(location), BcText.Blank(card.JobTitle),
                BcText.Blank(card.WorkArrangementCode), ContractedHoursPerWeek: null, BcText.NoDate(card.EmploymentDate), BcText.NoDate(card.ExitDate), record.LastModified);
        })];
    }
}
