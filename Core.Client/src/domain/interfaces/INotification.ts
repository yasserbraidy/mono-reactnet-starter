export type NotificationType =
    'Info' | 'Success' | 'Warning' | 'Error' | 'Announcement'
export type NotificationFilter = 'all' | 'unread' | 'archived'
export type TargetScope = 'All' | 'ByWorkspace' | 'ByUser'

export interface INotification {
    id: string
    title: string
    body: string
    type: NotificationType
    icon?: string | null
    link?: string | null
    isRead: boolean
    isArchived: boolean
    deliveredAt: string
    readAt?: string | null
    expiresAt?: string | null
    sentByUserId?: string | null
    sentByName?: string | null
}

export interface INotificationPage {
    items: INotification[]
    totalCount: number
    unreadCount: number
}

export interface ISentNotification {
    id: string
    title: string
    body: string
    type: NotificationType
    channels: number
    targetScope: TargetScope
    scheduledAt?: string | null
    sentAt?: string | null
    createdAt: string
    recipientCount: number
    readCount: number
}

export interface ISentNotificationDetail extends ISentNotification {
    unreadCount: number
    archivedCount: number
    link?: string | null
    expiresAt?: string | null
}

export interface SendNotificationInput {
    title: string
    body: string
    type: NotificationType
    icon?: string
    link?: string
    channels: number
    targeting: {
        scope: TargetScope
        workspaceIds: string[]
        userIds: string[]
    }
    scheduledAt?: string | null
    expiresAt?: string | null
}
