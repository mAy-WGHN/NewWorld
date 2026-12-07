namespace Portal.Infrastructure.Closing;

/// <summary>A module of the closing wizard: a checklist (with points) or an embedded form (<see cref="EmbeddedKey"/>). Maintained by the Head Office.</summary>
public sealed class ClosingModuleRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }

    /// <summary><c>Checklist</c> or <c>Embedded</c> (see <c>ClosingRules</c>).</summary>
    public required string Kind { get; set; }

    public string? EmbeddedKey { get; set; }
    public int Position { get; set; }
    public List<ClosingModuleItemRecord> Items { get; set; } = [];
}

public sealed class ClosingModuleItemRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ModuleId { get; set; }
    public int Position { get; set; }
    public required string Title { get; set; }
    public string? Hint { get; set; }
}

/// <summary>A row means: this module is shown (and mandatory) for the store.</summary>
public sealed class ClosingStoreModuleRecord
{
    public Guid StoreId { get; set; }
    public Guid ModuleId { get; set; }
}

/// <summary>
/// The closing of one store on one local day. <see cref="SnapshotJson"/> holds the modules and points as they were when the run started, so changes of a
/// module never change a run under way. A completed run is read-only.
/// </summary>
public sealed class ClosingRunRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public DateOnly Day { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public Guid StartedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedBy { get; set; }
    public required string SnapshotJson { get; set; }
}

/// <summary>A ticked point of a run: when and by whom. No notes, no pictures.</summary>
public sealed class ClosingRunCheckRecord
{
    public Guid RunId { get; set; }
    public Guid ItemId { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public Guid CheckedBy { get; set; }
}

/// <summary>
/// The drawn signature of the person who completed the steps of a run (PNG, class 2: never on the bus, not in the audit log). One per run; signing again replaces
/// it, un-ticking a point takes it away. Deleted with the run and with the erasure of the person.
/// </summary>
public sealed class ClosingRunSignatureRecord
{
    public Guid RunId { get; set; }
    public Guid SignedBy { get; set; }
    public DateTimeOffset SignedAt { get; set; }
    public required byte[] Png { get; set; }
}
