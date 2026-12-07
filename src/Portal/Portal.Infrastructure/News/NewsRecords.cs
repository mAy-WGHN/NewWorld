using Portal.Core.News;

namespace Portal.Infrastructure.News;

/// <summary>A post of the courier (decision 55). The text is a cleaned rich-text document (same check as the FAQ), <see cref="PeriodStart"/> the first day of its period.</summary>
public sealed class NewsPostRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Title { get; set; }
    public required string ContentJson { get; set; }
    public NewsScope Scope { get; set; }
    public DateOnly PeriodStart { get; set; }
    public bool Important { get; set; }
    public NewsStatus Status { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? PublishedBy { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}

/// <summary>That a person has seen a post (for the unread marks) and, for important posts, confirmed it ("Verstanden"). Not part of the audit log; goes with the person when data is erased.</summary>
public sealed class NewsReadRecord
{
    public Guid PostId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTimeOffset ReadAt { get; set; }

    /// <summary>When the person pressed "Verstanden" on an important post (null: only seen, or not important). Reading alone never sets it.</summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }
}
