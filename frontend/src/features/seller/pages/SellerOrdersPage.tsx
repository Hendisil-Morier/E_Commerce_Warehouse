import React, { useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { Eye, RotateCcw, ShoppingBag } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useUrlFilters } from "@/hooks/useUrlFilters";
import { operationsApiService } from "@/services/operationsApi.service";
import { PAYMENT_METHOD_LABELS } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

type TabValue =
  | "ALL"
  | "Pending"
  | "Preparing"
  | "Shipping"
  | "Delivered"
  | "Cancelled"
  | "Returns";

const STATUS_TABS: Array<{ value: TabValue; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Pending", label: "Chờ xác nhận" },
  { value: "Preparing", label: "Chờ lấy hàng" },
  { value: "Shipping", label: "Đang giao" },
  { value: "Delivered", label: "Đã giao" },
  { value: "Cancelled", label: "Đã hủy" },
  { value: "Returns", label: "Trả hàng" },
];

function classifySellerOrderTab(status: string): Exclude<TabValue, "ALL"> {
  if (status === "Returned") return "Returns";
  if (status === "Pending") return "Pending";
  if (["Confirmed", "Preparing", "ReadyToShip"].includes(status)) return "Preparing";
  if (["Shipped", "DeliveryFailed"].includes(status)) return "Shipping";
  if (["Delivered", "Completed"].includes(status)) return "Delivered";
  if (status === "Cancelled") return "Cancelled";
  return "Pending";
}

const DEFAULT_FILTERS = { status: "ALL", q: "" };

export const SellerOrdersPage: React.FC = () => {
  const navigate = useNavigate();
  const { filters, setFilter, resetFilters } = useUrlFilters({ defaults: DEFAULT_FILTERS });

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const ordersQuery = useQuery({
    queryKey: ["seller", "orders", { status: filters.status, search: filters.q.trim(), page, pageSize }],
    queryFn: () =>
      operationsApiService.getSellerOrders({
        status: filters.status !== "ALL" ? filters.status : undefined,
        search: filters.q.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const statusCountsQuery = useQuery({
    queryKey: ["seller", "orders", "status-counts"],
    queryFn: () => operationsApiService.getSellerOrderStatusCounts(),
    staleTime: 15_000,
  });

  const myOrders = useMemo(
    () => ordersQuery.data?.items ?? [],
    [ordersQuery.data]
  );

  const countByTab = useMemo(() => {
    const c = statusCountsQuery.data;
    if (c) {
      return {
        ALL: c.total,
        Pending: c.pending,
        Preparing: c.preparing,
        Shipping: c.shipping,
        Delivered: c.delivered,
        Cancelled: c.cancelled,
        Returns: c.returns,
      } as Record<string, number>;
    }
    const counts: Record<string, number> = {
      ALL: ordersQuery.data?.totalItems ?? myOrders.length,
      Pending: 0,
      Preparing: 0,
      Shipping: 0,
      Delivered: 0,
      Cancelled: 0,
      Returns: 0,
    };
    for (const o of myOrders) {
      const group = classifySellerOrderTab(o.status);
      counts[group] = (counts[group] ?? 0) + 1;
    }
    return counts;
  }, [statusCountsQuery.data, ordersQuery.data?.totalItems, myOrders]);

  const filtered = myOrders;

  return (
    <section>
      <PageHeader
        title="Đơn hàng của shop"
        subtitle="Danh sách đơn hàng của gian hàng, đồng bộ tự động với quy trình xuất kho và giao vận."
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc đơn con theo trạng thái">
        {STATUS_TABS.map((tab) => {
          const isActive = filters.status === tab.value;
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={isActive}
              className={`ew-tab-btn ${isActive ? "ew-tab-btn--active" : ""}`}
              onClick={() => {
                setPage(1);
                setFilter("status", tab.value);
              }}
            >
              <span>{tab.label}</span>
              <span className="ew-tab-count ks-tabular">{countByTab[tab.value] ?? 0}</span>
            </button>
          );
        })}
      </div>

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={filters.q}
            onChange={(val) => {
              setPage(1);
              setFilter("q", val);
            }}
            placeholder="Tìm theo mã đơn tổng (ORD-...) hoặc tên khách hàng..."
            ariaLabel="Tìm kiếm đơn hàng của shop"
          />
        </div>
        {(filters.status !== "ALL" || filters.q !== "") && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              setPage(1);
              resetFilters();
            }}
          >
            Đặt lại bộ lọc
          </Button>
        )}
      </div>

      {ordersQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : ordersQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(ordersQuery.error)}
            onRetry={() => ordersQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<ShoppingBag size={28} />}
            title="Không có đơn con nào khớp bộ lọc"
            description="Thử chuyển sang tab trạng thái khác hoặc xóa từ khóa tìm kiếm."
            action={
              <Button variant="secondary" onClick={resetFilters}>
                Xem tất cả đơn hàng
              </Button>
            }
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã đơn con / Đơn tổng</th>
                  <th>Ngày đặt</th>
                  <th>Khách hàng</th>
                  <th className="ew-table__cell--center">Số dòng hàng</th>
                  <th className="ew-table__cell--right">Tổng tiền</th>
                  <th>Thanh toán</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((ord) => (
                  <tr key={ord.sellerOrderId}>
                    <td>
                      <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                        #SO-{ord.sellerOrderId}
                      </div>
                      <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        Đơn tổng: {ord.orderCode}
                      </div>
                    </td>
                    <td className="ks-tabular" style={{ whiteSpace: "nowrap", fontSize: "0.84rem" }}>
                      {formatDate(ord.createdAt)}
                    </td>
                    <td>
                      <div style={{ fontWeight: 600, color: "var(--color-dark)" }}>{ord.customerName}</div>
                      <div style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        {ord.warehouseName ?? "Kho sàn"}
                      </div>
                    </td>
                    <td className="ew-table__cell--center ks-tabular">
                      {ord.itemCount} dòng
                    </td>
                    <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                      {formatCurrency(ord.subtotal)}
                    </td>
                    <td>
                      <div style={{ fontSize: "0.8rem", fontWeight: 600 }}>
                        {PAYMENT_METHOD_LABELS[ord.paymentMethod] ?? ord.paymentMethod}
                      </div>
                      <StatusBadge status={ord.paymentStatus} />
                    </td>
                    <td>
                      <StatusBadge status={ord.status} domain="sellerOrder" />
                    </td>
                    <td className="ew-table__cell--right">
                      <Button
                        variant="secondary"
                        size="sm"
                        leftIcon={<Eye size={14} />}
                        onClick={() => navigate(`/seller/orders/${ord.sellerOrderId}`)}
                      >
                        Chi tiết
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {ordersQuery.data && ordersQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={ordersQuery.data.page}
                pageSize={ordersQuery.data.pageSize}
                totalItems={ordersQuery.data.totalItems}
                totalPages={ordersQuery.data.totalPages}
                onPageChange={setPage}
                onPageSizeChange={(nextSize) => {
                  setPageSize(nextSize);
                  setPage(1);
                }}
              />
            </div>
          )}
        </div>
      )}
    </section>
  );
};
