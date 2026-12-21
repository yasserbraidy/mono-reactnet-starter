using Core.Domain.Common;
using Core.Domain.Identity;

namespace Core.Domain.Notifications;

public sealed class UserNotification : Entity
{
    public Guid NotificationId { get; set; }

    /// <summary>Same value as the parent notification (null = platform-wide).</summary>
    public Guid? WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset DeliveredAt { get; set; }

    public Notification Notification { get; set; } = null!;
    public User User { get; set; } = null!;
}
