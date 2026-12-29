using Portal.Core.StoreChecks;

namespace Portal.Infrastructure.StoreChecks;

/// <summary>A visit of a store (decision 70). A draft belongs to its auditor; a completed check is final.</summary>
public sealed class StoreCheckRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StoreId { get; set; }

    public StoreCheckType Type { get; set; }

    public DateOnly VisitDate { get; set; }

    /// <summary>The template version the check was started with; 0 is the built-in catalog.</summary>
    public int TemplateVersion { get; set; }

    public Guid AuditorId { get; set; }

    /// <summary><see cref="StoreCheckContent"/> as JSON.</summary>
    public string ContentJson { get; set; } = "{}";

    public int Version { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>A saved version of the points (decision 70); versions are never changed.</summary>
public sealed class StoreCheckTemplateRecord
{
    public int Version { get; set; }

    /// <summary>The sections as JSON.</summary>
    public string SectionsJson { get; set; } = "[]";

    public DateTimeOffset CreatedAt { get; set; }

    public Guid CreatedBy { get; set; }
}

public sealed class StoreCheckPhotoRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CheckId { get; set; }

    /// <summary>Item key or <c>section:&lt;key&gt;</c>.</summary>
    public string ItemKey { get; set; } = "";

    public string Extension { get; set; } = "";

    public Guid UploadedBy { get; set; }

    public DateTimeOffset UploadedAt { get; set; }
}

public interface IStoreCheckPhotoStorage
{
    Task SaveAsync(Guid id, string extension, Stream content, CancellationToken cancellationToken);

    /// <returns>The content, or <c>null</c> if there is no such file.</returns>
    Stream? Open(Guid id, string extension);

    void Delete(Guid id, string extension);
}

public sealed class FileSystemStoreCheckPhotoStorage(string root) : IStoreCheckPhotoStorage
{
    private string PathFor(Guid id, string extension) => Path.Combine(root, $"{id}.{extension}");

    public async Task SaveAsync(Guid id, string extension, Stream content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        await using var target = File.Create(PathFor(id, extension));
        await content.CopyToAsync(target, cancellationToken);
    }

    public Stream? Open(Guid id, string extension)
    {
        var path = PathFor(id, extension);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
    }

    public void Delete(Guid id, string extension)
    {
        var path = PathFor(id, extension);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
