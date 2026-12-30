using Portal.Infrastructure.Files;
using Portal.Core.Faqs;

namespace Portal.Infrastructure.Faqs;

/// <summary>Attachments as files in one folder (<c>Portal:Faq:AttachmentPath</c>, outside the application folder), named by id and extension.</summary>
public sealed class FileSystemFaqAttachmentStorage(string root) : FileFolder(root), IFaqAttachmentStorage;
