import { useEffect, useRef, useSyncExternalStore } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useToast } from "@/hooks/useToast";
import { notificationService } from "@/services/notification.service";
import { useAuthStore } from "@/stores/authStore";
import type {
  NotificationDto,
  NotificationQuery,
  NotificationUnreadCountDto,
} from "@/types/notification";

export type NotificationHubStatus = "disconnected" | "connecting" | "connected" | "reconnecting";

let hubStatus: NotificationHubStatus = "disconnected";
const statusListeners = new Set<() => void>();

function setHubStatus(next: NotificationHubStatus): void {
  if (hubStatus === next) return;
  hubStatus = next;
  statusListeners.forEach((listener) => listener());
}

function subscribeHubStatus(listener: () => void): () => void {
  statusListeners.add(listener);
  return () => {
    statusListeners.delete(listener);
  };
}

function getHubStatus(): NotificationHubStatus {
  return hubStatus;
}

export function useNotificationHubStatus(): NotificationHubStatus {
  return useSyncExternalStore(subscribeHubStatus, getHubStatus, getHubStatus);
}

export const NOTIFICATION_QUERY_KEYS = {
  all: ["notifications"] as const,
  list: (query: NotificationQuery) => ["notifications", "list", query] as const,
  unreadCount: ["notifications", "unread-count"] as const,
};

export function useNotifications(query: NotificationQuery = {}, enabled = true) {
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  return useQuery({
    queryKey: NOTIFICATION_QUERY_KEYS.list(query),
    queryFn: () => notificationService.getMyNotifications(query),
    enabled: isAuthenticated && enabled,
    staleTime: 10_000,
  });
}

export function useUnreadNotificationCount() {
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const status = useNotificationHubStatus();
  const isRealtimeConnected = status === "connected";

  return useQuery({
    queryKey: NOTIFICATION_QUERY_KEYS.unreadCount,
    queryFn: () => notificationService.getUnreadCount(),
    enabled: isAuthenticated,
    staleTime: 10_000,
    // Khi SignalR đang kết nối ổn định thì không cần polling liên tục; chỉ fallback 30s khi mất kết nối
    refetchInterval: isRealtimeConnected ? false : 30_000,
    refetchIntervalInBackground: false,
  });
}

export function useNotificationRealtime(): void {
  const queryClient = useQueryClient();
  const toast = useToast();
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const userId = useAuthStore((s) => s.user?.userId ?? null);
  const accessToken = useAuthStore((s) => s.accessToken);

  const toastRef = useRef(toast);
  useEffect(() => {
    toastRef.current = toast;
  }, [toast]);

  useEffect(() => {
    if (!isAuthenticated || !userId || !accessToken) {
      setHubStatus("disconnected");
      return;
    }

    let disposed = false;
    const seenIds = new Set<number>();
    const connection = notificationService.createHubConnection();

    connection.on("ReceiveNotification", (notification: NotificationDto) => {
      if (disposed) return;

      if (notification.notificationId > 0) {
        if (seenIds.has(notification.notificationId)) {
          return;
        }
        seenIds.add(notification.notificationId);
        if (seenIds.size > 100) {
          const oldest = seenIds.values().next().value;
          if (oldest !== undefined) seenIds.delete(oldest);
        }
      }

      queryClient.setQueryData<NotificationUnreadCountDto>(
        NOTIFICATION_QUERY_KEYS.unreadCount,
        (prev) => ({ unreadCount: (prev?.unreadCount ?? 0) + 1 })
      );
      void queryClient.invalidateQueries({ queryKey: NOTIFICATION_QUERY_KEYS.all });

      toastRef.current.info(notification.message, notification.title);
    });

    connection.on("NotificationReadUpdated", (payload: { unreadCount?: number }) => {
      if (disposed) return;
      if (typeof payload?.unreadCount === "number") {
        queryClient.setQueryData<NotificationUnreadCountDto>(
          NOTIFICATION_QUERY_KEYS.unreadCount,
          { unreadCount: payload.unreadCount }
        );
      }
      void queryClient.invalidateQueries({ queryKey: NOTIFICATION_QUERY_KEYS.all });
    });

    connection.onreconnecting(() => {
      if (!disposed) setHubStatus("reconnecting");
    });

    connection.onreconnected(() => {
      if (!disposed) {
        setHubStatus("connected");
        void queryClient.invalidateQueries({ queryKey: NOTIFICATION_QUERY_KEYS.all });
      }
    });

    connection.onclose(() => {
      if (!disposed) setHubStatus("disconnected");
    });

    setHubStatus("connecting");
    connection
      .start()
      .then(() => {
        if (!disposed) {
          setHubStatus("connected");
        }
      })
      .catch(() => {
        if (!disposed) {
          setHubStatus("disconnected");
        }
      });

    return () => {
      disposed = true;
      setHubStatus("disconnected");
      void connection.stop();
    };
  }, [isAuthenticated, userId, accessToken, queryClient]);
}

export function useMarkNotificationReadMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (notificationId: number) => notificationService.markAsRead(notificationId),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: NOTIFICATION_QUERY_KEYS.all });
    },
  });
}

export function useMarkAllNotificationsReadMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => notificationService.markAllAsRead(),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: NOTIFICATION_QUERY_KEYS.all });
    },
  });
}
