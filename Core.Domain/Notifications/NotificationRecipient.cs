using Core.Domain.Common;

namespace Core.Domain.Notifications;

public sealed class NotificationRecipient : Entity
{
    public Guid NotificationId { get; set; }

    /// <summary>Same value as the parent notification (null = platform-wide).</summary>
    public Guid? WorkspaceId { get; set; }
    public RecipientType RecipientType { get; set; }
    public Guid RecipientId { get; set; }

    public Notification Notification { get; set; } = null!;
}
