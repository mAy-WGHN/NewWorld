namespace Workforce.Core.Rosters;

public enum MixedRosterError
{
    Unknown = 0,
    InvalidName = 1,
    DuplicateName = 2,
    TooManyPeople = 3,
    UnknownPerson = 4,
}

/// <summary>
/// "Mischplan": a named selection of people of any stores (for example the relief staff, "Springer") whose rosters are shown together. Only the
/// selection is kept here; the shifts stay in BC.
/// </summary>
public sealed class MixedRoster
{
    public const int MaxNameLength = 60;
    public const int MaxPeople = 100;

    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; private set; } = string.Empty;

    /// <summary>The name without case, unique.</summary>
    public string NameKey { get; private set; } = string.Empty;

    public List<MixedRosterMember> Members { get; private set; } = [];

    /// <summary>Sets name and people; <c>null</c> if everything is fine, otherwise nothing is changed.</summary>
    public MixedRosterError? Change(string? name, IReadOnlyCollection<Guid> employeeIds)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > MaxNameLength)
        {
            return MixedRosterError.InvalidName;
        }

        var wanted = employeeIds.ToHashSet();
        if (wanted.Count > MaxPeople)
        {
            return MixedRosterError.TooManyPeople;
        }

        (Name, NameKey) = (trimmed, KeyOf(trimmed));
        Members.RemoveAll(m => !wanted.Contains(m.EmployeeId));
        Members.AddRange(wanted.Except(Members.Select(m => m.EmployeeId)).ToList().Select(id => new MixedRosterMember { MixedRosterId = Id, EmployeeId = id }));
        return null;
    }

    public static string KeyOf(string name) => name.Trim().ToUpperInvariant();
}

public sealed class MixedRosterMember
{
    public Guid MixedRosterId { get; init; }

    public Guid EmployeeId { get; init; }
}
