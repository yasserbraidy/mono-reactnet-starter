using Core.Domain.Common;

namespace Core.Domain.Notifications;

public sealed class Notification : AuditableEntity
{
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public NotificationType Type { get; set; }
    public string? Icon { get; set; }
    public string? Link { get; set; }
    public string? Metadata { get; set; }
    public NotificationChannel Channels { get; set; }
    public TargetScope TargetScope { get; set; }
    // ScheduledAt stored for future phase — dispatch is always immediate in Phase 1
    public DateTimeOffset? ScheduledAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public Guid CreatedByUserId { get; set; }

    /// <summary>The workspace this notification belongs to. Null = a platform-wide or system notification (security alerts, send to all users).</summary>
    public Guid? WorkspaceId { get; set; }
    public bool IsDeleted { get; set; }

    public List<NotificationRecipient> Recipients { get; set; } = [];
    public List<UserNotification> UserNotifications { get; set; } = [];
}
