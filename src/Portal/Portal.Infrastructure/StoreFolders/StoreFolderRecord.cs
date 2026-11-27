namespace Portal.Infrastructure.StoreFolders;

/// <summary>The share link of the OneDrive/SharePoint folder of a store (class 1). The portal does not read the folder; it only shows the link to those who may see it.</summary>
public sealed class StoreFolderRecord
{
    public Guid StoreId { get; set; }
    public required string Url { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public Guid? ChangedBy { get; set; }
}
