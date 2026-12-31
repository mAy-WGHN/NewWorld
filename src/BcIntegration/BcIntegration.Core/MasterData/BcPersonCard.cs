namespace BcIntegration.Core.MasterData;

public sealed record BcCodeName(string Code, string? Name);

/// <summary>Employee card and cashier card of a person, composed from the kept records. Workforce decides who sees which part.</summary>
public sealed record BcPersonCard(
    string PersonnelNumber,
    string FirstName,
    string LastName,
    bool Active,
    string? JobTitle,
    string? BusinessEmail,
    string? WorkArrangement,
    BcCodeName? WorkRole,
    BcCodeName? Region,
    BcCodeName? MainWorkLocation,
    IReadOnlyList<BcCodeName> OtherWorkLocations,
    DateOnly? EntryDate,
    DateOnly? ExitDate,
    bool MiniJob,
    bool WebTimeEntryAllowed,
    string? SupervisorNumber,
    string? SupervisorName,
    BcPrivateData Private,
    BcCashier? Cashier);

/// <summary>Sensitive: never on the bus, never in a log.</summary>
public sealed record BcPrivateData(string? Gender, DateOnly? BirthDate, string? Street, string? PostalCode, string? City, string? Phone, string? MobilePhone, string? Email);

public sealed record BcCashier(string StaffId, string? ReceiptName, string? PermissionGroup, bool Blocked, IReadOnlyList<BcCashierStore> Stores);

public sealed record BcCashierStore(string StoreNumber, string? Name, string? PermissionGroup);

/// <summary>Reads what is kept; BC is not asked.</summary>
public sealed class BcCardReader(IBcRecordStore store)
{
    /// <returns><c>null</c> if there is no card for the number.</returns>
    public async Task<BcPersonCard?> GetAsync(string personnelNumber, CancellationToken cancellationToken)
    {
        var own = await store.GetOfPersonAsync(personnelNumber, cancellationToken);
        if (own.FirstOrDefault(r => r.Kind == BcRecordKind.EmployeeCard)?.Read<EmployeeCardData>() is not { } card)
        {
            return null;
        }

        var regions = await NamesAsync(BcRecordKind.WorkRegion, cancellationToken);
        var roles = await NamesAsync(BcRecordKind.WorkRole, cancellationToken);
        var locationRecords = (await store.GetAsync(BcRecordKind.WorkLocation, cancellationToken)).Select(r => r.Read<WorkLocationData>()).ToList();
        var locations = locationRecords.ToDictionary(l => l.Code, l => BcText.Blank(l.Description), StringComparer.OrdinalIgnoreCase);

        var links = own.Where(r => r.Kind == BcRecordKind.EmployeeWorkLocation).Select(r => r.Read<EmployeeWorkLocationData>()).ToList();
        var main = links.FirstOrDefault(l => l.Primary)?.WorkLocation ?? BcText.Blank(card.WorkLocation);
        var region = BcText.Blank(card.WorkRegion) ?? BcText.Blank(locationRecords.FirstOrDefault(l => BcText.Same(l.Code, main))?.WorkRegion);
        var supervisor = BcText.Blank(card.SupervisorNo);
        var supervisorCard = supervisor is null
            ? null
            : (await store.GetOfPersonAsync(supervisor, cancellationToken)).FirstOrDefault(r => r.Kind == BcRecordKind.EmployeeCard)?.Read<EmployeeCardData>();

        return new BcPersonCard(
            card.No, card.FirstName ?? "", card.LastName ?? "", card.Active, BcText.Blank(card.JobTitle), BcText.Blank(card.BusinessEmail), BcText.Blank(card.WorkArrangementCode),
            Named(card.WorkRole, roles), Named(region, regions), Named(main, locations),
            [.. links.Where(l => !BcText.Same(l.WorkLocation, main)).Select(l => Named(l.WorkLocation, locations)!).OrderBy(l => l.Code, StringComparer.Ordinal)],
            BcText.NoDate(card.EmploymentDate), BcText.NoDate(card.ExitDate), card.Minijob, card.AllowWebTimeEntry, supervisor, supervisorCard?.Name,
            new BcPrivateData(
                card.Gender is "_x0020_" ? null : BcText.Blank(card.Gender), BcText.NoDate(card.Birthday),
                BcText.Blank(string.Join(", ", new[] { BcText.Blank(card.Address), BcText.Blank(card.Address2) }.Where(a => a is not null))),
                BcText.Blank(card.PostCode), BcText.Blank(card.City), BcText.Blank(card.PhoneNo), BcText.Blank(card.MobilePhoneNo), BcText.Blank(card.EMail)),
            Cashier(own));
    }

    private static BcCashier? Cashier(IReadOnlyList<BcRecord> own) =>
        own.FirstOrDefault(r => r.Kind == BcRecordKind.CashierCard)?.Read<CashierCardData>() is not { } cashier
            ? null
            : new BcCashier(
                cashier.StaffId, BcText.Blank(cashier.NameOnReceipt), BcText.Blank(cashier.PermissionGroup), cashier.Blocked,
                [
                    .. own.Where(r => r.Kind == BcRecordKind.CashierStore).Select(r => r.Read<CashierStoreData>())
                        .OrderBy(s => s.StoreNo, StringComparer.Ordinal)
                        .Select(s => new BcCashierStore(s.StoreNo, BcText.Blank(s.StoreName), BcText.Blank(s.PermissionGrp))),
                ]);

    private async Task<Dictionary<string, string?>> NamesAsync(BcRecordKind kind, CancellationToken cancellationToken) =>
        (await store.GetAsync(kind, cancellationToken)).Select(r => r.Read<CodeNameData>()).ToDictionary(c => c.Code, c => BcText.Blank(c.Description), StringComparer.OrdinalIgnoreCase);

    private static BcCodeName? Named(string? code, Dictionary<string, string?> names) =>
        BcText.Blank(code) is { } value ? new BcCodeName(value, names.GetValueOrDefault(value)) : null;
}
