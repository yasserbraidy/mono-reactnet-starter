using Core.Application.Common.Interfaces;
using Core.Domain.Events;

namespace Core.Application.Common.Events;

/// <summary>One push to send for a domain event: every device the user registered gets it.</summary>
public sealed record PushMessage(Guid UserId, string Title, string Body);

/// <summary>
/// Base class for a domain event that should reach people as a push notification (a request was approved, a report is ready, ...).
/// A feature derives from it, names its event type and says who gets which text; sending, token pruning and logging stay in
/// <see cref="IPushDeliveryService"/>. A user with no registered device is simply skipped.
/// <para>
/// Delivery is at least once: when any send failed for a reason that may pass (provider outage, quota) the handler throws, the outbox retries
/// with backoff, and a device that already got the message can get it a second time. A token the provider rejects is pruned and is not an error.
/// Per-workspace push settings and cost limits do not exist yet: every message is sent.
/// </para>
/// </summary>
public abstract class PushOutboxEventHandler(IPushDeliveryService pushDelivery) : IOutboxEventHandler
{
    public abstract string EventType { get; }

    /// <summary>The pushes for this event. Read only what the payload carries; look up names with the workspace of <see cref="OutboxEvent.WorkspaceId"/>.</summary>
    protected abstract IEnumerable<PushMessage> BuildMessages(OutboxEvent outboxEvent);

    public async Task HandleAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken)
    {
        var failed = 0;
        foreach (var message in BuildMessages(outboxEvent))
        {
            var result = await pushDelivery.SendToUserAsync(message.UserId, message.Title, message.Body, null, cancellationToken);
            failed += result.Failed;
        }

        if (failed > 0)
            throw new InvalidOperationException($"{failed} push send(s) failed and will be retried.");
    }
}
