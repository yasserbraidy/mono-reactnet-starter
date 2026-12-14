using Microsoft.EntityFrameworkCore;
using Core.Domain.Events;
using Core.Domain.Activity;
using Core.Domain.Identity;
using Core.Domain.Notifications;

namespace Core.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<User> Users { get; }
    DbSet<MfaSettings> MfaSettings { get; }
    DbSet<NotificationSettings> NotificationSettings { get; }
    DbSet<Address> Addresses { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<Workspace> Workspaces { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<UserActivityGroup> UserActivityGroups { get; }
    DbSet<UserActivityEvent> UserActivityEvents { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<NotificationRecipient> NotificationRecipients { get; }
    DbSet<UserNotification> UserNotifications { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
