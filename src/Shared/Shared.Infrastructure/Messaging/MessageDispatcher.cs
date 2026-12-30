using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shared.Messaging;
using Shared.Infrastructure.Diagnostics;

namespace Shared.Infrastructure.Messaging;

/// <summary>
/// Transport-independent receive path: finds the handler by message type, deserializes with <see cref="MessageJson"/>
/// and runs the handler once per message (inbox). Logs only type, IDs and exception types, never the body.
/// </summary>
public sealed partial class MessageDispatcher(
    IServiceScopeFactory scopes,
    MessageHandlerRegistry registry,
    ILogger<MessageDispatcher> logger)
{
    /// <summary>The <c>maxDeliveryCount</c> of the queues and subscriptions (infra): after that Service Bus dead-letters the message itself.</summary>
    private const int MaxDeliveryCount = 5;

    public async Task<DispatchResult> DispatchAsync(InboundMessage message, CancellationToken cancellationToken)
    {
        if (message.MessageType is null || !registry.TryGet(message.MessageType, out var registration))
        {
            return DeadLetter(message, "UnknownMessageType");
        }

        if (!Guid.TryParse(message.MessageId, out var messageId))
        {
            return DeadLetter(message, "InvalidMessageId");
        }

        object? body;
        try
        {
            body = JsonSerializer.Deserialize(message.Body, registration.MessageType, MessageJson.Options);
        }
        catch (JsonException)
        {
            body = null;
        }

        if (body is null)
        {
            return DeadLetter(message, "InvalidBody");
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var handled = await registration.Invoke(scope.ServiceProvider, body, messageId, cancellationToken);
            LogHandled(message.MessageType, messageId, handled ? "handled" : "duplicate");
            if (handled && message.MessageType.EndsWith("EmployeeDataErasureRequested", StringComparison.Ordinal))
            {
                LogErased(message.MessageType, messageId);
            }
            return new DispatchResult(handled ? DispatchOutcome.Completed : DispatchOutcome.Duplicate);
        }
        catch (PermanentMessageFailureException ex)
        {
            return DeadLetter(message, ex.ReasonCode);
        }
#pragma warning disable CA1031 // any other failure is treated as transient: redelivery, then the transport's dead-letter limit
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogRetry(message.MessageType, messageId, message.DeliveryCount, ExceptionDetails.Describe(ex));
            if (message.DeliveryCount >= MaxDeliveryCount)
            {
                LogGivenUp(message.MessageType, messageId, message.DeliveryCount);
            }

            return new DispatchResult(DispatchOutcome.Retry, ex.GetType().Name);
        }
    }

    private DispatchResult DeadLetter(InboundMessage message, string reason)
    {
        LogDeadLetter(message.MessageType ?? "(none)", message.MessageId ?? "(none)", reason);
        return new DispatchResult(DispatchOutcome.DeadLetter, reason);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{MessageType} {MessageId}: data of the person erased")]
    private partial void LogErased(string messageType, Guid messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "{MessageType} {MessageId} failed on its last delivery ({DeliveryCount}), goes to dead letter")]
    private partial void LogGivenUp(string messageType, Guid messageId, int deliveryCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{MessageType} {MessageId}: {Result}")]
    private partial void LogHandled(string messageType, Guid messageId, string result);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{MessageType} {MessageId} failed (delivery {DeliveryCount}), will be redelivered: {ExceptionType}")]
    private partial void LogRetry(string messageType, Guid messageId, int deliveryCount, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "{MessageType} {MessageId} moved to dead letter: {Reason}")]
    private partial void LogDeadLetter(string messageType, string messageId, string reason);
}
