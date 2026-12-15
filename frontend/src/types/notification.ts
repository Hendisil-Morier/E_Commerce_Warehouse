export interface NotificationDto {
  notificationId: number;
  type: string;
  title: string;
  message: string;
  linkUrl: string | null;
  isRead: boolean;
  createdAt: string;
}

export interface NotificationQuery {
  unreadOnly?: boolean;
  page?: number;
  pageSize?: number;
}

export interface NotificationPagedResult {
  items: NotificationDto[];
  page: number;
  pageSize: number;
  totalItems: number;
  totalPages: number;
}

export interface NotificationUnreadCountDto {
  unreadCount: number;
}
