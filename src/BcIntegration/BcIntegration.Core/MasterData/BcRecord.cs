using System.Text.Json;

namespace BcIntegration.Core.MasterData;

/// <summary>The master data pages of the extension "WGHN Inventur API" that are kept here completely.</summary>
public enum BcRecordKind
{
    Unknown = 0,
    WorkRegion = 1,
    WorkLocation = 2,
    EmployeeCard = 3,
    EmployeeWorkLocation = 4,
    CashierCard = 5,
    CashierStore = 6,
    WorkRole = 7,
    WorkShift = 8,
}

/// <summary>
/// A record as BC delivers it. <see cref="Data"/> is the whole JSON object, so a field that is needed later is already here; callers only ever get
/// the DTOs built from it. Passwords, pay and sales figures never arrive, the pages do not have them.
/// <c>Key</c> is the code or number in BC; <c>PersonnelNumber</c> says whose record it is (deleted with the person) and is <c>null</c> for lists.
/// </summary>
public sealed record BcRecord(BcRecordKind Kind, Guid BcSystemId, string Key, string? PersonnelNumber, string Data, DateTimeOffset LastModified)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public T Read<T>() => JsonSerializer.Deserialize<T>(Data, Json)!;
}

/// <summary>Fields of the employee card that are used so far.</summary>
public sealed record EmployeeCardData(
    string No,
    string? FirstName = null,
    string? LastName = null,
    string? JobTitle = null,
    bool Active = false,
    string? RetailStaffId = null,
    string? Gender = null,
    string? PhoneNo = null,
    string? MobilePhoneNo = null,
    string? EMail = null,
    string? BusinessEmail = null,
    string? WorkRegion = null,
    string? WorkArrangementCode = null,
    string? WorkLocation = null,
    string? WorkRole = null,
    string? Address = null,
    string? Address2 = null,
    string? PostCode = null,
    string? City = null,
    DateOnly? EmploymentDate = null,
    DateOnly? ExitDate = null,
    DateOnly? Birthday = null,
    bool Minijob = false,
    bool AllowWebTimeEntry = false,
    string? SupervisorNo = null)
{
    public string Name => $"{FirstName} {LastName}".Trim() is { Length: > 0 } name ? name : No;

    /// <summary>The number of the cashier card; without a link it is the personnel number.</summary>
    public string CashierId => BcText.Blank(RetailStaffId) ?? No;
}

public sealed record WorkLocationData(string Code, string? Description = null, string? WorkRegion = null, string? StoreNo = null);

public sealed record CodeNameData(string Code, string? Description = null);

public sealed record EmployeeWorkLocationData(string EmployeeNo, string WorkLocation, bool Primary = false);

public sealed record CashierCardData(string StaffId, string? NameOnReceipt = null, string? PermissionGroup = null, bool Blocked = false);

public sealed record CashierStoreData(string StaffId, string StoreNo, string? StoreName = null, string? PermissionGrp = null);

public static class BcText
{
    public static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>BC sends 0001-01-01 for an empty date.</summary>
    public static DateOnly? NoDate(DateOnly? value) => value is null || value.Value.Year <= 1 ? null : value;

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads the pages from BC (implemented by the BC client).</summary>
public interface IBcRecordSource
{
    /// <summary>Records changed after <paramref name="since"/>; all records if <c>null</c>. Personal records come without their owner.</summary>
    Task<IReadOnlyList<BcRecord>> GetRecordsAsync(BcRecordKind kind, DateTimeOffset? since, CancellationToken cancellationToken);
}

/// <summary>A person BC Integration has an internal ID for.</summary>
/// <remarks><c>PersonnelNumber</c> and <c>Name</c> are the last published ones, <c>null</c> without a published state.</remarks>
public sealed record KnownEmployee(Guid BcSystemId, Guid EmployeeId, string? PersonnelNumber, string? Name, bool Erased);

/// <summary>The kept records. Changes are committed with <see cref="IMasterDataStore.SaveChangesAsync"/>.</summary>
public interface IBcRecordStore
{
    Task<IReadOnlyList<KnownEmployee>> GetKnownEmployeesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<BcRecord>> GetAsync(BcRecordKind kind, CancellationToken cancellationToken);

    /// <summary>All personal records of a person: card, work locations, cashier card and stores.</summary>
    Task<IReadOnlyList<BcRecord>> GetOfPersonAsync(string personnelNumber, CancellationToken cancellationToken);

    /// <summary>Makes the kept records of the kind equal to <paramref name="records"/>: what BC no longer has is deleted.</summary>
    Task ReplaceAsync(BcRecordKind kind, IReadOnlyList<BcRecord> records, CancellationToken cancellationToken);

    Task UpsertAsync(IReadOnlyList<BcRecord> records, CancellationToken cancellationToken);
}
