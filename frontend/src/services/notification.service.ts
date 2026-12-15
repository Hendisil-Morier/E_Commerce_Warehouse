import * as signalR from "@microsoft/signalr";
import { API_ENDPOINTS } from "@/constants/endpoints";
import axiosClient, { API_BASE_URL } from "@/lib/axios";
import { useAuthStore } from "@/stores/authStore";
import type {
  NotificationDto,
  NotificationPagedResult,
  NotificationQuery,
  NotificationUnreadCountDto,
} from "@/types/notification";

function resolveNotificationHubUrl(): string {
  const base = API_BASE_URL.replace(/\/+$/, "");
  return `${base}/hubs/notifications`;
}

export const notificationService = {
  async getMyNotifications(
    query: NotificationQuery = {}
  ): Promise<NotificationPagedResult> {
    const cleanParams = Object.fromEntries(
      Object.entries(query).filter(
        ([, v]) => v !== undefined && v !== null && v !== ""
      )
    );
    const response = await axiosClient.get<NotificationPagedResult>(
      API_ENDPOINTS.NOTIFICATIONS.BASE,
      { params: cleanParams }
    );
    return response.data;
  },

  async getUnreadCount(): Promise<NotificationUnreadCountDto> {
    const response = await axiosClient.get<NotificationUnreadCountDto>(
      API_ENDPOINTS.NOTIFICATIONS.UNREAD_COUNT
    );
    return response.data;
  },

  async markAsRead(notificationId: number): Promise<NotificationDto> {
    const response = await axiosClient.post<NotificationDto>(
      API_ENDPOINTS.NOTIFICATIONS.READ(notificationId)
    );
    return response.data;
  },

  async markAllAsRead(): Promise<{ updatedCount: number }> {
    const response = await axiosClient.post<{ updatedCount: number }>(
      API_ENDPOINTS.NOTIFICATIONS.READ_ALL
    );
    return response.data;
  },

  createHubConnection(): signalR.HubConnection {
    return new signalR.HubConnectionBuilder()
      .withUrl(resolveNotificationHubUrl(), {
        accessTokenFactory: () => useAuthStore.getState().accessToken ?? "",
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();
  },
};
