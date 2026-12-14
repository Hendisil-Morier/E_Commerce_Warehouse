import React, { useState } from "react";
import { useNavigate } from "react-router-dom";
import { Bell, CheckCheck, Circle } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { Skeleton } from "@/components/ui/Skeleton";
import {
  useMarkAllNotificationsReadMutation,
  useMarkNotificationReadMutation,
  useNotifications,
} from "@/features/notifications/hooks/useNotifications";
import type { NotificationDto } from "@/types/notification";
import { useToast } from "@/hooks/useToast";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

export const NotificationsPage: React.FC = () => {
  const navigate = useNavigate();
  const toast = useToast();
  const [unreadOnly, setUnreadOnly] = useState(false);
  const [page, setPage] = useState(1);

  const { data, isLoading, isError, refetch } = useNotifications({
    unreadOnly: unreadOnly ? true : undefined,
    page,
    pageSize: 15,
  });

  const markReadMutation = useMarkNotificationReadMutation();
  const markAllMutation = useMarkAllNotificationsReadMutation();

  const items = data?.items ?? [];

  const handleOpenNotification = async (item: NotificationDto) => {
    if (!item.isRead) {
      try {
        await markReadMutation.mutateAsync(item.notificationId);
      } catch {
        // ignore
      }
    }
    if (item.linkUrl) {
      navigate(item.linkUrl);
    }
  };

  return (
    <div style={{ maxWidth: "920px", margin: "0 auto", padding: "12px 0" }}>
      <div
        className="ew-page-header"
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: "12px",
          marginBottom: "18px",
        }}
      >
        <div>
          <h1 className="ew-page-header__title">Thông báo của tôi</h1>
          <p className="ew-page-header__subtitle">
            Cập nhật đơn hàng, vận chuyển, kho và thông báo hệ thống.
          </p>
        </div>
        <Button
          variant="secondary"
          size="sm"
          leftIcon={<CheckCheck size={15} />}
          loading={markAllMutation.isPending}
          onClick={() =>
            markAllMutation.mutate(undefined, {
              onError: (err) => toast.error(getErrorMessage(err)),
            })
          }
        >
          Đánh dấu tất cả đã đọc
        </Button>
      </div>

      <div className="ks-tabs-bar" style={{ marginBottom: "16px" }}>
        <button
          type="button"
          className={`ks-tab-btn ${!unreadOnly ? "ks-tab-btn--active" : ""}`}
          onClick={() => {
            setUnreadOnly(false);
            setPage(1);
          }}
        >
          Tất cả
        </button>
        <button
          type="button"
          className={`ks-tab-btn ${unreadOnly ? "ks-tab-btn--active" : ""}`}
          onClick={() => {
            setUnreadOnly(true);
            setPage(1);
          }}
        >
          Chưa đọc
        </button>
      </div>

      {isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={14} />
        </div>
      ) : isError ? (
        <ErrorState
          title="Không tải được thông báo"
          message="Vui lòng thử lại sau."
          onRetry={() => void refetch()}
        />
      ) : items.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<Bell size={28} />}
            title={unreadOnly ? "Không có thông báo chưa đọc" : "Chưa có thông báo nào"}
            description="Mọi cập nhật mới về đơn hàng và vận hành sẽ hiển thị tại đây."
          />
        </div>
      ) : (
        <div className="ew-card" style={{ overflow: "hidden" }}>
          {items.map((item) => (
            <button
              key={item.notificationId}
              type="button"
              onClick={() => void handleOpenNotification(item)}
              style={{
                width: "100%",
                textAlign: "left",
                padding: "14px 18px",
                border: "none",
                borderBottom: "1px solid var(--color-border)",
                backgroundColor: item.isRead ? "#fff" : "#f0fdf4",
                cursor: "pointer",
                display: "flex",
                alignItems: "flex-start",
                gap: "12px",
              }}
            >
              <span style={{ marginTop: "5px", flexShrink: 0, width: "10px" }}>
                {!item.isRead && (
                  <Circle size={9} fill="var(--color-primary)" color="var(--color-primary)" />
                )}
              </span>
              <span style={{ flex: 1, minWidth: 0 }}>
                <span
                  style={{
                    display: "flex",
                    justifyContent: "space-between",
                    alignItems: "baseline",
                    gap: "12px",
                    flexWrap: "wrap",
                  }}
                >
                  <strong
                    style={{
                      fontSize: "14px",
                      fontWeight: item.isRead ? 600 : 700,
                      color: "var(--color-dark)",
                    }}
                  >
                    {item.title}
                  </strong>
                  <span style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                    {formatDate(item.createdAt)}
                  </span>
                </span>
                <span
                  style={{
                    display: "block",
                    fontSize: "13px",
                    color: "var(--color-muted)",
                    marginTop: "4px",
                  }}
                >
                  {item.message}
                </span>
              </span>
            </button>
          ))}
        </div>
      )}

      {data && data.totalPages > 1 && (
        <div style={{ marginTop: "16px", display: "flex", justifyContent: "center" }}>
          <Pagination
            page={data.page}
            pageSize={data.pageSize}
            totalItems={data.totalCount}
            totalPages={data.totalPages}
            onPageChange={(nextPage) => setPage(nextPage)}
          />
        </div>
      )}
    </div>
  );
};
