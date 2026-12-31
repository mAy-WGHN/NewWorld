using Workforce.Core.Employees;

namespace Workforce.Core.Rosters;

/// <summary>Privileges of the roster, registered with Access.</summary>
public static class RosterPrivileges
{
    public const string Read = "schedule:read";
    public const string ReadMixed = "schedule:read-mixed";
    public const string ManageMixed = "schedule:manage-mixed";

    public static readonly IReadOnlyList<(string Key, bool Scopable, string Description)> Catalog =
    [
        (Read, true, "Den freigegebenen Dienstplan der Filialen in der Reichweite ansehen (Schichten aus Business Central; Abwesenheiten nur als „Abwesend“, ohne Grund). Nur lesen."),
        (ReadMixed, false, "Mischdienstpläne ansehen, zum Beispiel den Springerplan: die freigegebenen Schichten ausgewählter Personen in allen Filialen. Nur lesen."),
        (ManageMixed, false, "Mischdienstpläne pflegen: anlegen, umbenennen, Personen auswählen und löschen (unter Verwalten, Dienstplan). Am Dienstplan in Business Central ändert das nichts."),
    ];
}

/// <summary>A shift of the released roster, or only "unavailable" on that day (without times and reason). BC leads it; nothing is stored here.</summary>
public sealed record RosterEntry(
    string PersonnelNumber, string Name, DateOnly Date, bool Unavailable, TimeOnly? Start, TimeOnly? End, bool EndsNextDay, decimal Hours, string? WorkRole, string? WorkLocation, string? WorkLocationName = null);

public interface IRosterGateway
{
    /// <summary><c>Unknown</c>: no work location in BC belongs to the store.</summary>
    Task<BcLookup<IReadOnlyList<RosterEntry>>> GetAsync(string storeNumber, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The released entries of these people in all stores.</summary>
    Task<BcLookup<IReadOnlyList<RosterEntry>>> GetForPeopleAsync(IReadOnlyList<string> personnelNumbers, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
