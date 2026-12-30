using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shared.Infrastructure.Diagnostics;

namespace Shared.Infrastructure.Messaging;

/// <summary>
/// Sends pending outbox messages through the transport. At-least-once: a crash between send and save
/// leads to a duplicate, which receivers drop via <see cref="InboxProcessor{TContext}"/>.
/// Logs only type, IDs and the exception type, never content (exception messages may contain payload).
/// </summary>
public sealed partial class OutboxDispatcher<TContext>(
    TContext db,
    IMessageTransport transport,
    TimeProvider time,
    ILogger<OutboxDispatcher<TContext>> logger) where TContext : DbContext
{
    private const int BatchSize = 100;
    private static readonly TimeSpan BacklogAge = TimeSpan.FromMinutes(5);

    /// <summary>Warns if messages have been waiting for longer than a few minutes: the other services are then out of date.</summary>
    public async Task ReportBacklogAsync(CancellationToken cancellationToken = default)
    {
        var waiting = db.Set<OutboxMessage>().Where(m => m.ProcessedAt == null);
        var oldest = await waiting.OrderBy(m => m.OccurredAt).Select(m => (DateTimeOffset?)m.OccurredAt).FirstOrDefaultAsync(cancellationToken);
        if (oldest is { } since && time.GetUtcNow() - since >= BacklogAge)
        {
            LogBacklog(await waiting.CountAsync(cancellationToken), (int)(time.GetUtcNow() - since).TotalMinutes);
        }
    }

    /// <returns>Number of messages sent successfully.</returns>
    public async Task<int> DispatchPendingAsync(CancellationToken cancellationToken = default)
    {
        var pending = await db.Set<OutboxMessage>()
            .Where(m => m.ProcessedAt == null)
            .OrderBy(m => m.OccurredAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var entry in pending)
        {
            try
            {
                await transport.SendAsync(
                    new OutboundMessage(entry.Id, entry.CorrelationId, entry.MessageType, entry.Kind, entry.Destination, entry.Payload, entry.OccurredAt),
                    cancellationToken);
                entry.ProcessedAt = time.GetUtcNow();
                sent++;
                LogSent(entry.MessageType, entry.Id, entry.CorrelationId);
            }
#pragma warning disable CA1031 // any transport failure keeps the message pending
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                entry.Attempts++;
                LogSendFailed(entry.MessageType, entry.Id, entry.CorrelationId, entry.Attempts, ExceptionDetails.Describe(ex));
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        return sent;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox backlog: {Count} messages waiting, the oldest for {Minutes} minutes")]
    private partial void LogBacklog(int count, int minutes);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Sent {MessageType} {MessageId} (correlation {CorrelationId})")]
    private partial void LogSent(string messageType, Guid messageId, Guid correlationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending {MessageType} {MessageId} (correlation {CorrelationId}) failed, attempt {Attempts}: {ExceptionType}")]
    private partial void LogSendFailed(string messageType, Guid messageId, Guid correlationId, int attempts, string exceptionType);
}
