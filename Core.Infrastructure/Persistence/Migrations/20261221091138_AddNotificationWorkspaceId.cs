using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261221091138_AddNotificationWorkspaceId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "WorkspaceId",
            table: "UserNotifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "WorkspaceId",
            table: "Notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "WorkspaceId",
            table: "NotificationRecipients",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "WorkspaceId",
            table: "NotificationOutboxMessages",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_UserNotifications_WorkspaceId",
            table: "UserNotifications",
            column: "WorkspaceId");

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_WorkspaceId",
            table: "Notifications",
            column: "WorkspaceId");

        // Backfill only where the workspace is certain: a notification sent to exactly one workspace (RecipientType 1 = Workspace).
        // Everything else stays NULL (platform-wide or unknown) and the column stays nullable: security alerts and
        // send-to-all notifications have no workspace. Existing columns and rows are never rewritten.
        migrationBuilder.Sql("""
            UPDATE "Notifications" n
            SET "WorkspaceId" = r."RecipientId"
            FROM "NotificationRecipients" r
            WHERE r."NotificationId" = n."Id" AND r."RecipientType" = 1
              AND (SELECT COUNT(*) FROM "NotificationRecipients" x WHERE x."NotificationId" = n."Id" AND x."RecipientType" = 1) = 1;
            """);
        migrationBuilder.Sql("""
            UPDATE "NotificationRecipients" r SET "WorkspaceId" = n."WorkspaceId"
            FROM "Notifications" n WHERE r."NotificationId" = n."Id" AND n."WorkspaceId" IS NOT NULL;
            UPDATE "UserNotifications" u SET "WorkspaceId" = n."WorkspaceId"
            FROM "Notifications" n WHERE u."NotificationId" = n."Id" AND n."WorkspaceId" IS NOT NULL;
            UPDATE "NotificationOutboxMessages" o SET "WorkspaceId" = n."WorkspaceId"
            FROM "Notifications" n WHERE o."NotificationId" = n."Id" AND n."WorkspaceId" IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_UserNotifications_WorkspaceId",
            table: "UserNotifications");

        migrationBuilder.DropIndex(
            name: "IX_Notifications_WorkspaceId",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "WorkspaceId",
            table: "UserNotifications");

        migrationBuilder.DropColumn(
            name: "WorkspaceId",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "WorkspaceId",
            table: "NotificationRecipients");

        migrationBuilder.DropColumn(
            name: "WorkspaceId",
            table: "NotificationOutboxMessages");
    }
}
