using Core.Domain.Events;

namespace Core.Application.Common.Interfaces;

/// <summary>
/// Handles one event type. Register it as a service (<c>services.AddScoped&lt;IOutboxEventHandler, MyHandler&gt;()</c>); the sender
/// finds it by <see cref="EventType"/>. Delivery is at least once: handle the same event id twice without a second effect.
/// Throwing means "try again later".
/// </summary>
public interface IOutboxEventHandler
{
    string EventType { get; }
    Task HandleAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken);
}

/// <summary>Outcome of one sender run, for the job log.</summary>
public sealed record DomainOutboxSummary(int Due, int Processed, int Retrying, int DeadLettered, int NotClaimed);

/// <summary>Runs the due domain events. Used by the tracked <c>DomainOutboxDispatch</c> job (every minute).</summary>
public interface IDomainOutboxProcessor
{
    Task<DomainOutboxSummary> ProcessDueAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes processed events older than the retention window; returns how many.</summary>
    Task<int> PurgeOldAsync(CancellationToken cancellationToken = default);
}
