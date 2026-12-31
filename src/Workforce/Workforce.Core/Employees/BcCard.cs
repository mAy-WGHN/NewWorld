namespace Workforce.Core.Employees;

public sealed record BcCodeName(string Code, string? Name);

/// <summary>
/// Employee and cashier card as BC leads them, kept by BC Integration and only passed through here. <c>Private</c> is <c>null</c> for whoever may not
/// see it. There is no password, pay or sales figure in it, BC does not deliver them.
/// </summary>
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
    BcPrivateData? Private,
    BcCashier? Cashier);

/// <summary>Sensitive (class 2): the person and <c>employee:read-private</c> only.</summary>
public sealed record BcPrivateData(string? Gender, DateOnly? BirthDate, string? Street, string? PostalCode, string? City, string? Phone, string? MobilePhone, string? Email);

public sealed record BcCashier(string StaffId, string? ReceiptName, string? PermissionGroup, bool Blocked, IReadOnlyList<BcCashierStore> Stores);

public sealed record BcCashierStore(string StoreNumber, string? Name, string? PermissionGroup);

/// <summary>Answer of BC Integration: found, unknown there, or not reachable.</summary>
public abstract record BcLookup<T>
{
    public sealed record Found(T Value) : BcLookup<T>;

    public sealed record Unknown : BcLookup<T>;

    public sealed record Unavailable : BcLookup<T>;
}

public interface IBcCardGateway
{
    Task<BcLookup<BcPersonCard>> GetAsync(string personnelNumber, CancellationToken cancellationToken);
}
