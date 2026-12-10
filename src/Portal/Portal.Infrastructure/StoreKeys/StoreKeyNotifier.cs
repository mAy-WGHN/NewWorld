using System.Security.Cryptography;
using System.Text;
using Notifications.Contracts;
using Shared.Infrastructure.Messaging;

namespace Portal.Infrastructure.StoreKeys;

/// <summary>
/// The notifications of the digital keys (decision 67), sent as <c>SendNotification</c> through the outbox in the same transaction as the change. They carry
/// <b>no data</b>: InApp and a generic push, the link leads to "Schlüssel", where the key and the person are shown. The id is derived from what happened,
/// so a redelivery is not shown twice.
/// </summary>
public sealed class StoreKeyNotifier(Outbox<PortalDbContext> outbox, TimeProvider time)
{
    /// <summary>To the recipient: a key is handed over to you, please confirm that you have it.</summary>
    public const string Requested = "portal.store-key-handover-requested.employee";

    /// <summary>To the former holder: the recipient has answered (confirmed or declined).</summary>
    public const string Decided = "portal.store-key-handover-decided.employee";

    /// <summary>To the recipient: the handover to you was taken back or has become void.</summary>
    public const string Withdrawn = "portal.store-key-handover-withdrawn.employee";

    public void Send(string template, Guid transferId, Guid recipient, Guid correlation)
    {
        var now = time.GetUtcNow();
        outbox.Send(new SendNotification(
            Guid.CreateVersion7(now), correlation, now, Deterministic($"{template}:{transferId}"), [recipient], template, new Dictionary<string, string>(),
            [NotificationChannel.InApp, NotificationChannel.Push], "/store-keys"));
    }

    private static Guid Deterministic(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text))[..16]);
}
