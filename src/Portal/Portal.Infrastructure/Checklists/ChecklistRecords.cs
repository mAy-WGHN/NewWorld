using Portal.Core.Checklists;

namespace Portal.Infrastructure.Checklists;

/// <summary>A named group of people who take care of points of the lists (for example HR, IT, Einkauf). Maintained in the portal with the templates.</summary>
public sealed class ChecklistGroupRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Optional link to a role of Access: everybody who has the role belongs to the group (besides the members added by hand).</summary>
    public string? RoleName { get; set; }
    public List<ChecklistGroupMemberRecord> Members { get; set; } = [];
}

public sealed class ChecklistGroupMemberRecord
{
    public Guid GroupId { get; set; }
    public Guid EmployeeId { get; set; }
}

/// <summary>The names of the roles of Access a person has (a copy from <c>PermissionsChanged</c>, newest version only). Used to fill groups of the lists from a role.</summary>
public sealed class PersonRolesRecord
{
    public Guid EmployeeId { get; set; }
    public long Version { get; set; }
    public string[] Roles { get; set; } = [];
}

/// <summary>A point of the template of the on- or offboarding list. Lists that exist already keep their own copy of the point.</summary>
public sealed class ChecklistTemplateItemRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public ChecklistKind Kind { get; set; }
    public int Position { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public ChecklistResponsible Responsible { get; set; }
    public Guid? GroupId { get; set; }
    /// <summary>Days relative to the entry date (onboarding) or the exit date (offboarding); negative = before.</summary>
    public int DueOffsetDays { get; set; }
}

/// <summary>The list of one person: onboarding (reference = entry date) or offboarding (reference = exit date). One of each kind per person.</summary>
public sealed class ChecklistRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }
    public ChecklistKind Kind { get; set; }
    public DateOnly ReferenceDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<ChecklistItemRecord> Items { get; set; } = [];
}

public sealed class ChecklistItemRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ChecklistId { get; set; }
    public int Position { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public ChecklistResponsible Responsible { get; set; }
    public Guid? GroupId { get; set; }
    public int DueOffsetDays { get; set; }
    public DateOnly DueOn { get; set; }
    public ChecklistItemState State { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public Guid? DoneBy { get; set; }
    public string? Note { get; set; }
    /// <summary>When the responsible people were told that the point is due (once).</summary>
    public DateTimeOffset? DueNotifiedAt { get; set; }
}

/// <summary>The settings of the lists, one row. <see cref="AutoFrom"/> empty: nobody gets a list automatically (lists can be started by hand).</summary>
public sealed class ChecklistSettingsRecord
{
    public int Id { get; set; } = 1;
    public DateOnly? AutoFrom { get; set; }
}
