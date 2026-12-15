import React, { useEffect, useRef, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { Bell, CheckCheck, Circle } from "lucide-react";
import {
  useMarkAllNotificationsReadMutation,
  useMarkNotificationReadMutation,
  useNotificationHubStatus,
  useNotifications,
  useUnreadNotificationCount,
} from "@/features/notifications/hooks/useNotifications";
import { useAuthStore } from "@/stores/authStore";
import { useToast } from "@/hooks/useToast";
import type { NotificationDto } from "@/types/notification";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

interface NotificationBellProps {
  allNotificationsRoute: string;
}

export const NotificationBell: React.FC<NotificationBellProps> = ({
  allNotificationsRoute,
}) => {
  const navigate = useNavigate();
  const toast = useToast();
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const [open, setOpen] = useState(false);
  const containerRef = useRef<HTMLDivElement | null>(null);

  const hubStatus = useNotificationHubStatus();
  const { data: unreadData } = useUnreadNotificationCount();
  const { data: listData, isLoading, isError, refetch } = useNotifications(
    { page: 1, pageSize: 10 },
    open
  );
  const markReadMutation = useMarkNotificationReadMutation();
  const markAllMutation = useMarkAllNotificationsReadMutation();

  useEffect(() => {
    if (!open) return;
    const handleClickOutside = (e: MouseEvent) => {
      if (containerRef.current && !containerRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") setOpen(false);
    };
    document.addEventListener("mousedown", handleClickOutside);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handleClickOutside);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [open]);

  if (!isAuthenticated) {
    return null;
  }

  const unreadCount = unreadData?.unreadCount ?? 0;
  const badgeLabel = unreadCount > 99 ? "99+" : String(unreadCount);
  const items = listData?.items ?? [];

  const handleItemClick = async (item: NotificationDto) => {
    setOpen(false);
    if (!item.isRead) {
      try {
        await markReadMutation.mutateAsync(item.notificationId);
      } catch {
        // Không chặn điều hướng nếu đánh dấu đọc lỗi tạm thời
      }
    }
    navigate(item.linkUrl || allNotificationsRoute);
  };

  return (
    <div ref={containerRef} style={{ position: "relative" }}>
      <button
        type="button"
        onClick={() => setOpen((prev) => !prev)}
        aria-label={`Thông báo (${unreadCount} chưa đọc)`}
        aria-expanded={open}
        style={{
          position: "relative",
          display: "inline-flex",
          alignItems: "center",
          justifyContent: "center",
          width: "38px",
          height: "38px",
          borderRadius: "10px",
          border: "1px solid var(--color-border)",
          backgroundColor: "#fff",
          color: "var(--color-dark)",
          cursor: "pointer",
        }}
      >
        <Bell size={18} aria-hidden="true" />
        {unreadCount > 0 && (
          <span
            className="ks-tabular"
            style={{
              position: "absolute",
              top: "-5px",
              right: "-5px",
              minWidth: "18px",
              height: "18px",
              padding: "0 5px",
              borderRadius: "999px",
              backgroundColor: "#dc2626",
              color: "#fff",
              fontSize: "11px",
              fontWeight: 700,
              lineHeight: "18px",
              textAlign: "center",
              border: "2px solid #fff",
            }}
          >
            {badgeLabel}
          </span>
        )}
      </button>

      {open && (
        <div
          role="dialog"
          aria-label="Danh sách thông báo"
          style={{
            position: "absolute",
            right: 0,
            top: "calc(100% + 8px)",
            width: "360px",
            maxWidth: "calc(100vw - 24px)",
            backgroundColor: "#fff",
            borderRadius: "12px",
            border: "1px solid var(--color-border)",
            boxShadow: "0 14px 36px rgba(15, 23, 42, 0.14)",
            zIndex: 80,
            overflow: "hidden",
          }}
        >
          <div
            style={{
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              padding: "12px 14px",
              borderBottom: "1px solid var(--color-border)",
              backgroundColor: "#f8fafc",
            }}
          >
            <div style={{ display: "inline-flex", alignItems: "center", gap: "8px" }}>
              <strong style={{ fontSize: "14px", color: "var(--color-dark)" }}>
                Thông báo {unreadCount > 0 ? `(${unreadCount})` : ""}
              </strong>
              <span
                title={
                  hubStatus === "connected"
                    ? "Đã kết nối thông báo trực tiếp (Real-time)"
                    : "Đang đồng bộ định kỳ"
                }
                style={{
                  display: "inline-flex",
                  alignItems: "center",
                  gap: "4px",
                  fontSize: "11px",
                  fontWeight: 600,
                  color: hubStatus === "connected" ? "#15803d" : "#64748b",
                }}
              >
                <span
                  style={{
                    width: "7px",
                    height: "7px",
                    borderRadius: "999px",
                    backgroundColor: hubStatus === "connected" ? "#22c55e" : "#94a3b8",
                  }}
                />
                {hubStatus === "connected" ? "Trực tiếp" : "Đồng bộ"}
              </span>
            </div>
            <button
              type="button"
              disabled={unreadCount === 0 || markAllMutation.isPending}
              onClick={() =>
                markAllMutation.mutate(undefined, {
                  onError: (err) => toast.error(getErrorMessage(err)),
                })
              }
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "4px",
                fontSize: "12px",
                fontWeight: 600,
                color: unreadCount > 0 ? "var(--color-primary)" : "var(--color-muted)",
                background: "transparent",
                border: "none",
                cursor: unreadCount > 0 ? "pointer" : "default",
                padding: 0,
              }}
            >
              <CheckCheck size={14} /> Đánh dấu tất cả đã đọc
            </button>
          </div>

          <div style={{ maxHeight: "360px", overflowY: "auto" }}>
            {isLoading ? (
              <div style={{ padding: "20px", textAlign: "center", fontSize: "13px", color: "var(--color-muted)" }}>
                Đang tải thông báo...
              </div>
            ) : isError ? (
              <div style={{ padding: "20px", textAlign: "center", fontSize: "13px", color: "#dc2626" }}>
                Không tải được thông báo.{" "}
                <button
                  type="button"
                  onClick={() => void refetch()}
                  style={{ color: "var(--color-primary)", fontWeight: 600, background: "none", border: "none", cursor: "pointer" }}
                >
                  Thử lại
                </button>
              </div>
            ) : items.length === 0 ? (
              <div style={{ padding: "26px 16px", textAlign: "center", fontSize: "13px", color: "var(--color-muted)" }}>
                Bạn chưa có thông báo nào.
              </div>
            ) : (
              items.map((item) => (
                <button
                  key={item.notificationId}
                  type="button"
                  onClick={() => void handleItemClick(item)}
                  style={{
                    width: "100%",
                    textAlign: "left",
                    padding: "12px 14px",
                    border: "none",
                    borderBottom: "1px solid var(--color-border)",
                    backgroundColor: item.isRead ? "#fff" : "#f0fdf4",
                    cursor: "pointer",
                    display: "flex",
                    alignItems: "flex-start",
                    gap: "10px",
                  }}
                >
                  <span style={{ marginTop: "4px", flexShrink: 0 }}>
                    {!item.isRead && (
                      <Circle size={8} fill="var(--color-primary)" color="var(--color-primary)" />
                    )}
                  </span>
                  <span style={{ flex: 1, minWidth: 0 }}>
                    <span
                      style={{
                        display: "block",
                        fontSize: "13px",
                        fontWeight: item.isRead ? 500 : 700,
                        color: "var(--color-dark)",
                      }}
                    >
                      {item.title}
                    </span>
                    <span
                      style={{
                        display: "block",
                        fontSize: "12px",
                        color: "var(--color-muted)",
                        marginTop: "2px",
                        lineHeight: 1.4,
                      }}
                    >
                      {item.message}
                    </span>
                    <span
                      style={{
                        display: "block",
                        fontSize: "11px",
                        color: "#94a3b8",
                        marginTop: "4px",
                      }}
                    >
                      {formatDate(item.createdAt)}
                    </span>
                  </span>
                </button>
              ))
            )}
          </div>

          <div
            style={{
              padding: "10px 14px",
              textAlign: "center",
              backgroundColor: "#f8fafc",
              borderTop: "1px solid var(--color-border)",
            }}
          >
            <Link
              to={allNotificationsRoute}
              onClick={() => setOpen(false)}
              style={{
                fontSize: "13px",
                fontWeight: 600,
                color: "var(--color-primary)",
                textDecoration: "none",
              }}
            >
              Xem tất cả thông báo
            </Link>
          </div>
        </div>
      )}
    </div>
  );
};
