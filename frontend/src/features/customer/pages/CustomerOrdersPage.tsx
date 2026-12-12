import React, { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { ChevronRight, Package, Search, ShoppingCart, X } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { Pagination } from "@/components/ui/Pagination";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useMyOrderStatusCounts, useMyOrders } from "@/features/customer/hooks/useOrders";
import type { OrderStatusCountsDto } from "@/types/order";
import { formatCurrency, formatDate } from "@/utils/formatters";

const ORDER_STATUS_TABS: Array<{
  value: string;
  label: string;
  countKey: keyof OrderStatusCountsDto;
}> = [
  { value: "ALL", label: "Tất cả", countKey: "total" },
  { value: "PendingPayment", label: "Chờ thanh toán", countKey: "pendingPayment" },
  { value: "Pending", label: "Chờ xác nhận", countKey: "pending" },
  { value: "Preparing", label: "Chờ lấy hàng", countKey: "preparing" },
  { value: "Shipping", label: "Đang giao", countKey: "shipping" },
  { value: "Delivered", label: "Đã giao", countKey: "delivered" },
  { value: "Cancelled", label: "Đã hủy", countKey: "cancelled" },
  { value: "Returns", label: "Trả hàng", countKey: "returns" },
];

export const CustomerOrdersPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const activeStatus = searchParams.get("status") || "ALL";
  const urlQ = searchParams.get("q") || "";
  const page = Math.max(1, Number(searchParams.get("page") || "1") || 1);

  const [searchInput, setSearchInput] = useState<string>(urlQ);
  const [prevUrlQ, setPrevUrlQ] = useState<string>(urlQ);

  if (prevUrlQ !== urlQ) {
    setPrevUrlQ(urlQ);
    setSearchInput(urlQ);
  }

  useEffect(() => {
    const trimmed = searchInput.trim();
    if (trimmed === urlQ) return;
    const timer = window.setTimeout(() => {
      setSearchParams(
        (prev) => {
          const next = new URLSearchParams(prev);
          if (trimmed) next.set("q", trimmed);
          else next.delete("q");
          next.set("page", "1");
          return next;
        },
        { replace: true }
      );
    }, 350);
    return () => window.clearTimeout(timer);
  }, [searchInput, urlQ, setSearchParams]);

  const updateParams = (updates: { status?: string; q?: string; page?: number }) => {
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      if (updates.status !== undefined) {
        if (updates.status === "ALL") next.delete("status");
        else next.set("status", updates.status);
      }
      if (updates.q !== undefined) {
        if (updates.q) next.set("q", updates.q);
        else next.delete("q");
      }
      if (updates.page !== undefined) {
        if (updates.page <= 1) next.delete("page");
        else next.set("page", String(updates.page));
      }
      return next;
    });
  };

  const { data: counts } = useMyOrderStatusCounts();
  const { data, isLoading, isError, refetch } = useMyOrders({
    status: activeStatus === "ALL" ? undefined : activeStatus,
    q: urlQ || undefined,
    page,
    pageSize: 10,
  });

  const orders = data?.items ?? [];

  return (
    <div>
      <div className="ew-page-header" style={{ marginBottom: "18px" }}>
        <div>
          <h1 className="ew-page-header__title">Đơn hàng của tôi</h1>
          <p className="ew-page-header__subtitle">
            Theo dõi trạng thái đơn tổng, từng đơn con theo shop, thanh toán và hủy đơn.
          </p>
        </div>
      </div>

      <div className="ks-tabs-bar" role="tablist" aria-label="Lọc đơn hàng theo trạng thái">
        {ORDER_STATUS_TABS.map((tab) => {
          const count = counts?.[tab.countKey];
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={activeStatus === tab.value}
              className={`ks-tab-btn ${
                activeStatus === tab.value ? "ks-tab-btn--active" : ""
              }`}
              onClick={() => updateParams({ status: tab.value, page: 1 })}
            >
              <span>{tab.label}</span>
              {typeof count === "number" && (
                <span
                  className="ks-tabular"
                  style={{
                    marginLeft: "6px",
                    fontSize: "11px",
                    opacity: activeStatus === tab.value ? 0.95 : 0.75,
                  }}
                >
                  ({count})
                </span>
              )}
            </button>
          );
        })}
      </div>

      <div style={{ marginBottom: "20px" }}>
        <div className="ew-control-wrap">
          <label
            htmlFor="customer-order-search"
            style={{ position: "absolute", width: "1px", height: "1px", overflow: "hidden" }}
          >
            Tìm kiếm đơn hàng
          </label>
          <span className="ew-control__addon-left">
            <Search size={17} aria-hidden="true" />
          </span>
          <input
            id="customer-order-search"
            type="text"
            className="ew-control ew-control--has-left ew-control--has-right"
            placeholder="Tìm theo mã đơn hàng hoặc tên sản phẩm..."
            value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)}
          />
          {searchInput && (
            <span className="ew-control__addon-right">
              <button
                type="button"
                className="ew-icon-btn"
                aria-label="Xóa từ khóa tìm kiếm"
                onClick={() => {
                  setSearchInput("");
                  updateParams({ q: "", page: 1 });
                }}
              >
                <X size={15} />
              </button>
            </span>
          )}
        </div>
      </div>

      {isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : isError ? (
        <ErrorState
          title="Không tải được danh sách đơn hàng"
          message="Vui lòng thử lại sau."
          onRetry={() => void refetch()}
        />
      ) : orders.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<Package size={28} />}
            title="Chưa có đơn hàng nào phù hợp"
            description="Hãy khám phá sản phẩm hoặc kiểm tra giỏ hàng để tạo đơn hàng mới."
            action={
              <div style={{ display: "flex", gap: "10px", justifyContent: "center" }}>
                <Link to={ROUTES.PRODUCTS} className="ew-btn ew-btn--primary ew-btn--md">
                  Khám phá sản phẩm
                </Link>
                <Link to={ROUTES.CART} className="ew-btn ew-btn--secondary ew-btn--md">
                  <ShoppingCart size={15} aria-hidden="true" />
                  <span>Xem giỏ hàng</span>
                </Link>
              </div>
            }
          />
        </div>
      ) : (
        <div style={{ display: "flex", flexDirection: "column", gap: "12px" }}>
          {orders.map((order) => (
            <Link
              key={order.orderId}
              to={`/orders/${order.orderId}`}
              className="ew-card"
              style={{
                padding: "16px 20px",
                textDecoration: "none",
                color: "inherit",
                display: "flex",
                justifyContent: "space-between",
                alignItems: "center",
                gap: "16px",
              }}
            >
              <div>
                <div style={{ display: "flex", alignItems: "center", gap: "10px", marginBottom: "6px" }}>
                  <strong style={{ fontSize: "15px" }}>{order.orderCode}</strong>
                  <StatusBadge status={order.orderStatus} />
                  <StatusBadge status={order.paymentStatus} />
                </div>
                <div style={{ fontSize: "13px", color: "var(--color-muted)" }}>
                  {formatDate(order.createdAt)} • {order.sellerOrderCount} shop •{" "}
                  {order.totalItemCount} sản phẩm • {order.paymentMethod}
                </div>
              </div>
              <div style={{ display: "flex", alignItems: "center", gap: "12px" }}>
                <div style={{ textAlign: "right" }}>
                  <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Tổng thanh toán</div>
                  <strong className="ks-tabular" style={{ fontSize: "16px", color: "var(--color-primary)" }}>
                    {formatCurrency(order.totalAmount)}
                  </strong>
                </div>
                <ChevronRight size={18} color="var(--color-muted)" />
              </div>
            </Link>
          ))}

          {data && data.totalPages > 1 && (
            <Pagination
              page={data.page}
              pageSize={data.pageSize}
              totalItems={data.totalCount}
              totalPages={data.totalPages}
              onPageChange={(nextPage) => updateParams({ page: nextPage })}
            />
          )}
        </div>
      )}
    </div>
  );
};
