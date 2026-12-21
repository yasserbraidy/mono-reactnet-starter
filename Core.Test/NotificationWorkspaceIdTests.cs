using Core.Application.Features.Notifications.Commands.SendNotification;
using Core.Domain.Identity;
using Core.Domain.Notifications;
using Core.Test.Infrastructure;
using Xunit;

namespace Core.Test;

/// <summary>
/// The notification tables carry a nullable <c>WorkspaceId</c>: the workspace of the notification, copied to its recipients
/// and per-user rows; null means platform-wide.
/// </summary>
[Collection("Integration")]
public sealed class NotificationWorkspaceIdTests(PgContainerFixture pg) : IntegrationTestBase(pg)
{
    private static User MakeUser(Guid roleId, Guid? workspaceId, string localPart)
    {
        var id = Guid.NewGuid();
        return new User
        {
            Id = id,
            Email = $"{localPart}@test.local",
            FirstName = localPart,
            PasswordHash = "x",
            IsPlatformAdmin = roleId == SuperAdminRoleId,
            LastWorkspaceId = workspaceId,
            IsActive = true,
            Mfa = new MfaSettings { UserId = id },
            Notifications = new NotificationSettings { UserId = id }
        };
    }

    private static SendNotificationCommand Send(NotificationTargeting targeting) => new(
        Title: "T", Body: "B", Type: NotificationType.Info, Icon: null, Link: null, Metadata: null,
        Channels: NotificationChannel.Internal, Targeting: targeting, ScheduledAt: null, ExpiresAt: null);

    /// <summary>A notification sent to exactly one workspace stores that workspace on itself, its recipient row and each user row.</summary>
    [Fact]
    public async Task Send_to_one_workspace_stores_the_workspace_id_on_every_row()
    {
        var workspace = new Workspace { Id = Guid.NewGuid(), Name = $"w-{Uid()}" };
        var admin = MakeUser(SuperAdminRoleId, null, $"sa-{Uid()}");
        var member = MakeUser(UserRoleId, workspace.Id, $"m-{Uid()}");

        await using var db = SeedDb();
        db.Workspaces.Add(workspace);
        db.Users.AddRange(admin, member);
        db.WorkspaceMemberships.Add(new WorkspaceMembership
        {
            Id = Guid.NewGuid(), UserId = member.Id, WorkspaceId = workspace.Id,
            RoleId = UserRoleId, IsActive = true, JoinedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        await using var ctx = As(admin.Id, admin.Email);
        var result = await ctx.Sender.Send(Send(new NotificationTargeting(TargetScope.ByWorkspace, [workspace.Id], null)));
        Assert.True(result.IsSuccess);

        await using var verify = SeedDb();
        Assert.Equal(workspace.Id, verify.Notifications.Single(n => n.Id == result.Value).WorkspaceId);
        Assert.All(verify.NotificationRecipients.Where(r => r.NotificationId == result.Value), r => Assert.Equal(workspace.Id, r.WorkspaceId));
        Assert.All(verify.UserNotifications.Where(u => u.NotificationId == result.Value), u => Assert.Equal(workspace.Id, u.WorkspaceId));
    }

    /// <summary>A platform-wide send to all users has no workspace: the column stays null.</summary>
    [Fact]
    public async Task Send_to_all_users_leaves_the_workspace_id_null()
    {
        var admin = MakeUser(SuperAdminRoleId, null, $"sa-{Uid()}");
        await using var db = SeedDb();
        db.Users.Add(admin);
        await db.SaveChangesAsync();

        await using var ctx = As(admin.Id, admin.Email);
        var result = await ctx.Sender.Send(Send(new NotificationTargeting(TargetScope.All, null, null)));
        Assert.True(result.IsSuccess);

        await using var verify = SeedDb();
        Assert.Null(verify.Notifications.Single(n => n.Id == result.Value).WorkspaceId);
        Assert.All(verify.UserNotifications.Where(u => u.NotificationId == result.Value), u => Assert.Null(u.WorkspaceId));
    }
}
