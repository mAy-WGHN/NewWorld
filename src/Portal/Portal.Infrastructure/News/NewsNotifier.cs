using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Shared.Infrastructure.Messaging;

namespace Portal.Infrastructure.News;

/// <summary>
/// Tells everybody who has not left that there is something new in the courier (decision 55): <c>SendNotification</c> through the outbox in the same transaction
/// as the release, InApp and a generic push, <b>no content</b>. The notification service takes at most 1000 people per command, so the people go in blocks.
/// The ids derive from the post and the moment of release, so a redelivery is not shown twice.
/// </summary>
public sealed class NewsNotifier(Outbox<PortalDbContext> outbox, PortalDbContext db, TimeProvider time)
{
    public const string Published = "portal.news-published.employee";
    public const string Important = "portal.news-important.employee";
    public const int BlockSize = 1000;

    /// <returns>How many people were told.</returns>
    public async Task<int> NotifyEveryoneAsync(Guid postId, bool important, DateOnly today, Guid except, CancellationToken cancellationToken)
    {
        var people = await db.People.AsNoTracking().Where(p => p.EmployeeId != except && (p.ExitDate == null || p.ExitDate >= today)).Select(p => p.EmployeeId).OrderBy(id => id).ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        var template = important ? Important : Published;
        var block = 0;
        foreach (var recipients in people.Chunk(BlockSize))
        {
            outbox.Send(new SendNotification(
                Guid.CreateVersion7(now), postId, now, new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{template}:{postId}:{now.UtcTicks}:{block++}"))[..16]), [.. recipients], template,
                new Dictionary<string, string>(), [NotificationChannel.InApp, NotificationChannel.Push], "/news"));
        }

        return people.Count;
    }
}
