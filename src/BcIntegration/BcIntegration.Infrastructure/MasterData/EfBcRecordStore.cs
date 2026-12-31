using BcIntegration.Core.MasterData;
using Microsoft.EntityFrameworkCore;

namespace BcIntegration.Infrastructure.MasterData;

public sealed class EfBcRecordStore(BcIntegrationDbContext db) : IBcRecordStore
{
    public async Task<IReadOnlyList<KnownEmployee>> GetKnownEmployeesAsync(CancellationToken cancellationToken) =>
        await (
            from mapping in db.IdMappings.AsNoTracking()
            where mapping.EntityType == nameof(MasterDataEntity.Employee)
            join state in db.EmployeeStates on mapping.InternalId equals state.EmployeeId into states
            from state in states.DefaultIfEmpty()
            select new KnownEmployee(
                mapping.BcSystemId, mapping.InternalId, state == null ? null : state.PersonnelNumber, state == null ? null : state.Name,
                db.ErasedEmployees.Any(e => e.EmployeeId == mapping.InternalId)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BcRecord>> GetAsync(BcRecordKind kind, CancellationToken cancellationToken) =>
        [.. (await db.BcRecords.AsNoTracking().Where(r => r.Kind == kind.ToString()).ToListAsync(cancellationToken)).Select(ToRecord)];

    public async Task<IReadOnlyList<BcRecord>> GetOfPersonAsync(string personnelNumber, CancellationToken cancellationToken) =>
        [.. (await db.BcRecords.AsNoTracking().Where(r => r.PersonnelNumber == personnelNumber).ToListAsync(cancellationToken)).Select(ToRecord)];

    public async Task ReplaceAsync(BcRecordKind kind, IReadOnlyList<BcRecord> records, CancellationToken cancellationToken)
    {
        var kept = records.Select(r => r.BcSystemId).ToHashSet();
        var rows = await db.BcRecords.Where(r => r.Kind == kind.ToString()).ToListAsync(cancellationToken);
        db.BcRecords.RemoveRange(rows.Where(r => !kept.Contains(r.BcSystemId)));
        await UpsertAsync(records, cancellationToken);
    }

    public async Task UpsertAsync(IReadOnlyList<BcRecord> records, CancellationToken cancellationToken)
    {
        foreach (var record in records)
        {
            var row = await db.BcRecords.FindAsync([record.Kind.ToString(), record.BcSystemId], cancellationToken);
            if (row is null)
            {
                row = new BcRecordRow { Kind = record.Kind.ToString(), BcSystemId = record.BcSystemId, Key = record.Key, Data = record.Data };
                db.BcRecords.Add(row);
            }

            row.Key = record.Key;
            row.PersonnelNumber = record.PersonnelNumber;
            row.Data = record.Data;
            row.LastModified = record.LastModified;
        }
    }

    private static BcRecord ToRecord(BcRecordRow r) => new(Enum.Parse<BcRecordKind>(r.Kind), r.BcSystemId, r.Key, r.PersonnelNumber, r.Data, r.LastModified);
}
