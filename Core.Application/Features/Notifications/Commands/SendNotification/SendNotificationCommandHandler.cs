using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Core.Application.Common;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Interfaces.Repositories;
using Core.Application.Common.Models;
using Core.Application.Common.Notifications;
using Core.Application.Common.Options;
using Core.Domain.Identity;
using Core.Domain.Notifications;

namespace Core.Application.Features.Notifications.Commands.SendNotification;

public sealed class SendNotificationCommandHandler(
    ICallerContextService callerContextService,
    IWorkspaceMembershipRepository workspaceMembershipRepository,
    INotificationRepository notificationRepository,
    IUserRepository userRepository,
    INotificationPusher notificationPusher,
    INotificationOutboxScheduler outboxScheduler,
    IOptions<NotificationOutboxOptions> outboxOptions,
    ILogger<SendNotificationCommandHandler> logger) : IRequestHandler<SendNotificationCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(SendNotificationCommand request, CancellationToken cancellationToken)
    {
        var callerResult = await callerContextService.GetAsync(cancellationToken);
        if (!callerResult.IsSuccess)
            return Result<Guid>.Failure(callerResult.Error);
        var caller = callerResult.Value!;

        if (!caller.PermissionNames.Contains(PermissionCatalog.Names.NotificationsManage))
            return Result<Guid>.Failure(Error.Forbidden("Notifications.Forbidden",
                "You do not have permission to send notifications."));

        if (!caller.IsPlatformAdmin)
        {
            if (request.Targeting.Scope == TargetScope.All)
                return Result<Guid>.Failure(Error.Forbidden("Notifications.Forbidden",
                    "Only SuperAdmin can send to all users."));

            // A3 (architect decision 4): a non-platform sender may only target their own
            // current workspace — ByWorkspace with exactly that workspace, or ByUser naming
            // active members of it. Platform admins can target anything.
            if (request.Targeting.Scope == TargetScope.ByWorkspace)
            {
                if (request.Targeting.WorkspaceIds is null || request.Targeting.WorkspaceIds.Count != 1 || request.Targeting.WorkspaceIds[0] != caller.WorkspaceId)
                    return Result<Guid>.Failure(Error.Forbidden("Notifications.OutOfScope", "You can only target your current workspace."));
            }
            else if (request.Targeting.Scope == TargetScope.ByUser)
            {
                var targetUserIds = request.Targeting.UserIds ?? [];
                var memberIds = await workspaceMembershipRepository.GetActiveUserIdsByWorkspaceIdsAsync([caller.WorkspaceId], cancellationToken);
                if (targetUserIds.Any(id => !memberIds.Contains(id)))
                    return Result<Guid>.Failure(Error.Forbidden("Notifications.OutOfScope", "One or more recipients are not active members of your workspace."));
            }
        }

        var now = DateTimeOffset.UtcNow;

        // Workspace of the notification: the sender's session workspace for a workspace admin, the single targeted workspace for a platform
        // admin, otherwise null (a platform-wide send to all users or several workspaces).
        Guid? notificationWorkspaceId = !caller.IsPlatformAdmin
            ? caller.WorkspaceId
            : request.Targeting is { Scope: TargetScope.ByWorkspace, WorkspaceIds.Count: 1 } ? request.Targeting.WorkspaceIds[0] : null;

        var notification = new Notification
        {
            Id              = Guid.NewGuid(),
            Title           = request.Title,
            Body            = request.Body,
            Type            = request.Type,
            Icon            = request.Icon,
            Link            = request.Link,
            Metadata        = request.Metadata,
            Channels        = request.Channels,
            TargetScope     = request.Targeting.Scope,
            ScheduledAt     = request.ScheduledAt,
            ExpiresAt       = request.ExpiresAt,
            SentAt          = now,
            CreatedByUserId = caller.UserId,
            WorkspaceId     = notificationWorkspaceId
        };

        notificationRepository.Add(notification);

        if (request.Targeting.Scope == TargetScope.ByWorkspace && request.Targeting.WorkspaceIds?.Count > 0)
        {
            notificationRepository.AddRecipients(request.Targeting.WorkspaceIds.Select(workspaceId =>
                new NotificationRecipient
                {
                    Id            = Guid.NewGuid(),
                    NotificationId = notification.Id,
                    WorkspaceId   = notification.WorkspaceId,
                    RecipientType = RecipientType.Workspace,
                    RecipientId   = workspaceId
                }));
        }
        else if (request.Targeting.Scope == TargetScope.ByUser && request.Targeting.UserIds?.Count > 0)
        {
            notificationRepository.AddRecipients(request.Targeting.UserIds.Select(userId =>
                new NotificationRecipient
                {
                    Id            = Guid.NewGuid(),
                    NotificationId = notification.Id,
                    WorkspaceId   = notification.WorkspaceId,
                    RecipientType = RecipientType.User,
                    RecipientId   = userId
                }));
        }

        List<Guid> recipientUserIds = request.Targeting.Scope switch
        {
            TargetScope.All      => await userRepository.GetAllActiveUserIdsAsync(cancellationToken),
            TargetScope.ByWorkspace => await workspaceMembershipRepository.GetActiveUserIdsByWorkspaceIdsAsync(
                                        request.Targeting.WorkspaceIds!, cancellationToken),
            TargetScope.ByUser   => await userRepository.GetActiveUserIdsByIdsAsync(
                                        request.Targeting.UserIds!, cancellationToken),
            _                    => []
        };

        notificationRepository.AddUserNotifications(recipientUserIds.Select(userId =>
            new UserNotification
            {
                Id             = Guid.NewGuid(),
                NotificationId = notification.Id,
                WorkspaceId    = notification.WorkspaceId,
                UserId         = userId,
                IsRead         = false,
                IsArchived     = false,
                DeliveredAt    = now
            }));

        // WhatsApp (Plan.md Phase 10): one outbox row per recipient with a usable phone number, saved in the same transaction as the
        // notification. The job engine sends them, retries failures with backoff and dead-letters the rest.
        var queuedWhatsApp = 0;
        if (request.Channels.HasFlag(NotificationChannel.WhatsApp))
        {
            queuedWhatsApp = await QueueWhatsAppAsync(notification, recipientUserIds, now, cancellationToken);
        }

        await notificationRepository.SaveChangesAsync(cancellationToken);

        if (queuedWhatsApp > 0)
            outboxScheduler.EnqueueDispatch();

        if ((request.Channels & ~(NotificationChannel.Internal | NotificationChannel.WhatsApp)) != NotificationChannel.None)
        {
            logger.LogWarning(
                "Notification {NotificationId} has channels that are not delivered yet ({Channels}) — Email and SMS stay no-ops",
                notification.Id, request.Channels);
        }

        var dto = new NotificationPushDto(
            Guid.Empty,
            notification.Id,
            notification.Title,
            notification.Body,
            notification.Type,
            notification.Icon,
            notification.Link,
            notification.ExpiresAt,
            now);

        foreach (var userId in recipientUserIds)
        {
            await notificationPusher.PushNewNotificationAsync(userId, dto, cancellationToken);
        }

        logger.LogInformation(
            "Notification {NotificationId} sent to {RecipientCount} recipients by {CallerId}",
            notification.Id, recipientUserIds.Count, caller.UserId);

        return Result<Guid>.Success(notification.Id);
    }

    private async Task<int> QueueWhatsAppAsync(
        Notification notification, List<Guid> recipientUserIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (recipientUserIds.Count == 0)
            return 0;

        var phones = await userRepository.GetFirstPhoneNumbersAsync(recipientUserIds, cancellationToken);
        var body = NotificationTemplates.RenderWhatsApp(
            notification.Type, notification.Title, notification.Body, notification.Link, outboxOptions.Value.WhatsAppTemplates);

        var messages = new List<NotificationOutboxMessage>();
        foreach (var phone in phones)
        {
            if (!WhatsAppAddress.TryNormalize(phone.DialCode, phone.Number, out var e164))
                continue;   // a number we cannot turn into E.164 is never guessed at

            messages.Add(new NotificationOutboxMessage
            {
                Id = Guid.NewGuid(),
                NotificationId = notification.Id,
                WorkspaceId    = notification.WorkspaceId,
                UserId = phone.UserId,
                Channel = NotificationChannel.WhatsApp,
                Recipient = e164,
                Body = body,
                Status = NotificationOutboxStatus.Pending,
                AttemptCount = 0,
                NextAttemptAt = now,
                CreatedAt = now
            });
        }

        notificationRepository.AddOutboxMessages(messages);
        logger.LogInformation(
            "Notification {NotificationId}: {Queued} WhatsApp message(s) queued, {Skipped} recipient(s) skipped (no usable phone number)",
            notification.Id, messages.Count, recipientUserIds.Count - messages.Count);
        return messages.Count;
    }
}
