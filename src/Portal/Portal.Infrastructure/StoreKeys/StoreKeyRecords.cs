using Portal.Core.StoreKeys;

namespace Portal.Infrastructure.StoreKeys;

/// <summary>
/// The digital counterpart of a physical key of a store (decision 67): it says who holds the physical key. A key is only deactivated, never deleted
/// (the history keeps it). The holder changes only through a confirmed handover or an assignment by the administration.
/// </summary>
public sealed class StoreKeyRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The person who holds the physical key; <c>null</c> if nobody does (new key, or the holder was erased).</summary>
    public Guid? HolderId { get; set; }

    public DateTimeOffset? HolderSince { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// One step in the life of a key: a handover (waiting, confirmed, declined or taken back) or an assignment. <see cref="FromId"/> is the holder at that time
/// (none for the first assignment); an erased person is kept as <see cref="Guid.Empty"/>. At most one step per key is <see cref="StoreKeyTransferStatus.Pending"/>.
/// </summary>
public sealed class StoreKeyTransferRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid KeyId { get; set; }
    public Guid StoreId { get; set; }
    public Guid? FromId { get; set; }
    public Guid ToId { get; set; }
    public StoreKeyTransferStatus Status { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public Guid RequestedBy { get; set; }
    public DateTimeOffset? RespondedAt { get; set; }
    public Guid? RespondedBy { get; set; }
}
