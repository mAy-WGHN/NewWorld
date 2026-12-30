using Portal.Infrastructure.Files;
using Portal.Core.Faqs;

namespace Portal.Infrastructure.Faqs;

/// <summary>Images as files in one folder (<c>Portal:Faq:ImagePath</c>, outside the application folder), named by id and extension.</summary>
public sealed class FileSystemFaqImageStorage(string root) : FileFolder(root), IFaqImageStorage;
