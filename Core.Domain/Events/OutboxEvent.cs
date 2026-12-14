using Core.Domain.Common;

namespace Core.Domain.Events;

/// <summary>
/// A domain event waiting to be handled (for example OrderPlaced). A command handler adds the row in the
/// same SaveChanges as its own change, so the event exists if and only if the change was saved. A sender picks the due rows up and
/// runs the registered handler for <see cref="Type"/>; delivery is at least once, so every handler must be idempotent (use <see cref="Entity.Id"/>).
/// <para>
/// State is derived, there is no status column: <see cref="ProcessedAt"/> set = done; not set and <see cref="Attempts"/> below the
/// maximum = due when <see cref="NextAttemptAt"/> has passed; not set and attempts used up = dead-lettered (kept with <see cref="LastError"/>).
/// </para>
/// </summary>
public sealed class OutboxEvent : Entity
{
    /// <summary>The workspace the event belongs to; null for a global event. No foreign key, so the row outlives the workspace.</summary>
    public Guid? WorkspaceId { get; set; }

    /// <summary>Event name, the key of the handler registry (for example <c>OrderPlaced</c>).</summary>
    public string Type { get; set; } = null!;

    public string AggregateType { get; set; } = null!;
    public Guid AggregateId { get; set; }

    /// <summary>JSON the handler reads. No secrets and no personal data beyond ids.</summary>
    public string Payload { get; set; } = "{}";

    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }

    /// <summary>Due time. While a worker holds the event this is pushed forward by the claim lease, so two workers never run it together.</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>Short description of the last failure (type and message, never a payload).</summary>
    public string? LastError { get; set; }

    /// <summary>Builds a due event; add it to the context before the SaveChanges of the change it belongs to.</summary>
    public static OutboxEvent Create(string type, string aggregateType, Guid aggregateId, string payloadJson, Guid? workspaceId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        WorkspaceId = workspaceId,
        Type = type,
        AggregateType = aggregateType,
        AggregateId = aggregateId,
        Payload = payloadJson,
        OccurredAt = now,
        NextAttemptAt = now,
    };
}
