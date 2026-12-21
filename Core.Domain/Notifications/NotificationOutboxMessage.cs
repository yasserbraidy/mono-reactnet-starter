using Core.Domain.Common;

namespace Core.Domain.Notifications;

public enum NotificationOutboxStatus
{
    /// <summary>Waiting for its first attempt or for the next retry (<see cref="NotificationOutboxMessage.NextAttemptAt"/>).</summary>
    Pending = 1,

    /// <summary>The provider accepted the message.</summary>
    Sent = 2,

    /// <summary>Gave up: attempts exhausted, or the provider refused it for a reason a retry cannot fix (invalid number, no
    /// WhatsApp account, bad credentials). Kept as the dead-letter record until the retention window passes.</summary>
    DeadLetter = 3
}

/// <summary>
/// One external-channel message (today: WhatsApp) for one recipient of a notification. The rendered text is stored as sent
/// so every retry carries the same message. The row is the durable outbox: the background job engine delivers it and the row
/// records the outcome. There is deliberately no queue broker — see Plan.md Phase 10.
/// </summary>
public sealed class NotificationOutboxMessage : Entity
{
    public Guid NotificationId { get; set; }

    /// <summary>Same value as the parent notification (null = platform-wide).</summary>
    public Guid? WorkspaceId { get; set; }
    public Notification Notification { get; set; } = null!;

    /// <summary>The user the notification was addressed to (no FK: the row is short-lived and must survive the user's deletion).</summary>
    public Guid UserId { get; set; }

    /// <summary>The external channel; a single flag of <see cref="NotificationChannel"/> (never Internal).</summary>
    public NotificationChannel Channel { get; set; }

    /// <summary>Destination in the channel's own form: an E.164 phone number (<c>+15551234567</c>) for WhatsApp.</summary>
    public string Recipient { get; set; } = null!;

    /// <summary>The rendered message text.</summary>
    public string Body { get; set; } = null!;

    public NotificationOutboxStatus Status { get; set; } = NotificationOutboxStatus.Pending;
    public int AttemptCount { get; set; }

    /// <summary>When the next attempt is due while <see cref="Status"/> is Pending; null once finished.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>Claim lease: a worker that picked the message up holds it until this moment, so two workers never send it twice.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Provider error code of the last failed attempt (Twilio: <c>21211</c>), when it gave one.</summary>
    public string? LastErrorCode { get; set; }

    /// <summary>Short, sanitised description of the last failure — never a credential, never the provider's raw response.</summary>
    public string? LastError { get; set; }
}
