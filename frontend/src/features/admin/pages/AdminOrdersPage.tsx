import React, { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Eye, Lock, RotateCcw, ShoppingBag, Store, Truck } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { InspectionDrawer } from "@/components/common/InspectionDrawer";
import { PageHeader } from "@/components/common/PageHeader";
import { StatusTimeline } from "@/components/common/StatusTimeline";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { Input } from "@/components/ui/Input";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { operationsApiService } from "@/services/operationsApi.service";
import { PAYMENT_METHOD_LABELS, type OrderStatus, type PaymentMethod } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

const ORDER_STATUS_OPTIONS: Array<{ value: "ALL" | OrderStatus; label: string }> = [
  { value: "ALL", label: "Tất cả trạng thái đơn tổng" },
  { value: "PendingPayment", label: "Chờ thanh toán" },
  { value: "Confirmed", label: "Đã xác nhận" },
  { value: "Processing", label: "Đang xử lý" },
  { value: "PartiallyShipped", label: "Giao một phần" },
  { value: "Shipped", label: "Đang giao hàng" },
  { value: "Completed", label: "Hoàn thành" },
  { value: "Cancelled", label: "Đã hủy" },
  { value: "Expired", label: "Hết hạn thanh toán" },
];

export const AdminOrdersPage: React.FC = () => {
  const [statusFilter, setStatusFilter] = useState<"ALL" | OrderStatus>("ALL");
  const [fromDate, setFromDate] = useState("");
  const [toDate, setToDate] = useState("");
  const [query, setQuery] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [selectedId, setSelectedId] = useState<number | null>(null);

  const ordersQuery = useQuery({
    queryKey: ["admin", "orders", { statusFilter, fromDate, toDate, search: query.trim(), page, pageSize }],
    queryFn: () =>
      operationsApiService.getAdminOrders({
        status: statusFilter !== "ALL" ? statusFilter : undefined,
        search: query.trim() || undefined,
        from: fromDate ? `${fromDate}T00:00:00Z` : undefined,
        to: toDate ? `${toDate}T23:59:59Z` : undefined,
        page,
        pageSize,
      }),
  });

  const detailQuery = useQuery({
    queryKey: ["admin", "order-detail", selectedId],
    queryFn: () => operationsApiService.getAdminOrderById(selectedId!),
    enabled: selectedId !== null && selectedId > 0,
  });

  const orders = ordersQuery.data?.items ?? [];
  const selected = detailQuery.data ?? null;

  return (
    <section>
      <PageHeader
        title="Đơn hàng toàn sàn"
        subtitle="Tra cứu toàn bộ đơn hàng tổng, các đơn con theo từng gian hàng, thanh toán và vận đơn trên sàn."
        badge={
          <span className="ew-chip">
            <Lock size={12} aria-hidden="true" />
            <span>Chế độ chỉ xem · Đối soát</span>
          </span>
        }
      />

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px", flexWrap: "wrap" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={query}
            onChange={(val) => {
              setQuery(val);
              setPage(1);
            }}
            placeholder="Tìm mã đơn tổng (ORD-...), tên người nhận hoặc SĐT..."
            ariaLabel="Tìm đơn hàng toàn sàn"
          />
        </div>
        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc trạng thái đơn tổng"
            value={statusFilter}
            options={ORDER_STATUS_OPTIONS}
            onChange={(e) => {
              setStatusFilter(e.target.value as "ALL" | OrderStatus);
              setPage(1);
            }}
          />
        </div>
        <div className="ew-date-range">
          <Input
            type="date"
            aria-label="Từ ngày"
            value={fromDate}
            onChange={(e) => setFromDate(e.target.value)}
            style={{ width: "155px" }}
          />
          <span style={{ color: "var(--color-muted)" }}>→</span>
          <Input
            type="date"
            aria-label="Đến ngày"
            value={toDate}
            onChange={(e) => setToDate(e.target.value)}
            style={{ width: "155px" }}
          />
        </div>
        {(query || statusFilter !== "ALL" || fromDate || toDate) && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              setQuery("");
              setStatusFilter("ALL");
              setFromDate("");
              setToDate("");
            }}
          >
            Đặt lại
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
      ) : orders.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<ShoppingBag size={28} />}
            title="Không tìm thấy đơn tổng nào"
            description="Thử thay đổi khoảng ngày, trạng thái hoặc từ khóa tìm kiếm."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã đơn tổng / Ngày đặt</th>
                  <th className="ew-table__cell--center">Số đơn con / SP</th>
                  <th className="ew-table__cell--right">Tổng tiền (TotalAmount)</th>
                  <th>Thanh toán</th>
                  <th>Trạng thái đơn</th>
                  <th className="ew-table__cell--right">Chi tiết</th>
                </tr>
              </thead>
              <tbody>
                {orders.map((ord) => (
                  <tr key={ord.orderId}>
                    <td>
                      <div className="ks-tabular" style={{ fontWeight: 800, color: "var(--color-dark)" }}>
                        {ord.orderCode}
                      </div>
                      <div className="ks-tabular" style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                        {formatDate(ord.createdAt)}
                      </div>
                    </td>
                    <td className="ew-table__cell--center ks-tabular">
                      {ord.sellerOrderCount} shop · {ord.totalItemCount} SP
                    </td>
                    <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 800, color: "var(--color-dark)" }}>
                      {formatCurrency(ord.totalAmount)}
                    </td>
                    <td>
                      <div style={{ fontSize: "0.82rem", fontWeight: 600 }}>
                        {PAYMENT_METHOD_LABELS[ord.paymentMethod as PaymentMethod] ?? ord.paymentMethod}
                      </div>
                      <div style={{ marginTop: "3px" }}>
                        <StatusBadge status={ord.paymentStatus} />
                      </div>
                    </td>
                    <td>
                      <StatusBadge status={ord.orderStatus} domain="order" />
                    </td>
                    <td className="ew-table__cell--right">
                      <Button
                        variant="secondary"
                        size="sm"
                        leftIcon={<Eye size={14} />}
                        onClick={() => setSelectedId(ord.orderId)}
                      >
                        Xem đơn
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

      <InspectionDrawer
        isOpen={selectedId !== null}
        title={selected ? `Đơn tổng ${selected.orderCode}` : `Đơn hàng #${selectedId ?? ""}`}
        subtitle={selected ? `${selected.recipientName} (${selected.recipientPhone}) · ${formatDate(selected.createdAt)}` : undefined}
        headerBadge={
          selected ? <StatusBadge status={selected.orderStatus} domain="order" size="md" /> : undefined
        }
        onClose={() => setSelectedId(null)}
      >
        {detailQuery.isLoading ? (
          <Skeleton lines={6} height={22} />
        ) : detailQuery.isError ? (
          <ErrorState
            message={getErrorMessage(detailQuery.error)}
            onRetry={() => detailQuery.refetch()}
          />
        ) : selected ? (
          <>
            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Tổng hợp tài chính (Orders)</span>
              <div className="ew-info-list ks-tabular">
                <div className="ew-info-row">
                  <span className="ew-info-key">Tiền hàng (Subtotal)</span>
                  <span className="ew-info-val">{formatCurrency(selected.subtotal)}</span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Phí vận chuyển (ShippingFee)</span>
                  <span className="ew-info-val">+{formatCurrency(selected.shippingFee)}</span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Giảm giá (DiscountAmount)</span>
                  <span className="ew-info-val">-{formatCurrency(selected.discountAmount)}</span>
                </div>
                <div className="ew-info-row" style={{ borderTop: "1px solid var(--color-border)", paddingTop: "8px" }}>
                  <strong>Tổng thanh toán (TotalAmount)</strong>
                  <strong style={{ color: "var(--color-primary)", fontSize: "1.05rem" }}>
                    {formatCurrency(selected.totalAmount)}
                  </strong>
                </div>
                {selected.payments[0] && (
                  <div className="ew-info-row">
                    <span className="ew-info-key">Thanh toán</span>
                    <span className="ew-info-val">
                      {PAYMENT_METHOD_LABELS[selected.payments[0].paymentMethod as PaymentMethod] ??
                        selected.payments[0].paymentMethod}
                      {selected.payments[0].transactionCode
                        ? ` (${selected.payments[0].transactionCode})`
                        : ""}
                    </span>
                  </div>
                )}
              </div>
            </div>

            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">
                Đơn con tách theo Seller ({selected.sellerOrders.length})
              </span>
              {selected.sellerOrders.map((so) => (
                <div
                  key={so.sellerOrderId}
                  className="ew-card"
                  style={{ padding: "14px", display: "flex", flexDirection: "column", gap: "10px" }}
                >
                  <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: "8px" }}>
                    <div style={{ display: "flex", alignItems: "center", gap: "6px", fontWeight: 700 }}>
                      <Store size={14} color="var(--color-primary)" aria-hidden="true" />
                      <span className="ks-tabular">#SO-{so.sellerOrderId}</span>
                      <span>· {so.sellerBusinessName}</span>
                    </div>
                    <StatusBadge status={so.status} domain="sellerOrder" />
                  </div>

                  {so.items.map((it) => (
                    <div key={it.orderItemId} className="ew-line-item" style={{ padding: "8px 10px" }}>
                      <div>
                        <div style={{ fontWeight: 600, fontSize: "0.84rem" }}>
                          {it.productName}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.74rem", color: "var(--color-muted)" }}>
                          SKU: {it.sku} · x{it.quantity}
                        </div>
                      </div>
                      <strong className="ks-tabular" style={{ fontSize: "0.84rem" }}>
                        {formatCurrency(it.lineTotal)}
                      </strong>
                    </div>
                  ))}

                  {so.shipment && (
                    <div className="ew-notice ew-notice--info" style={{ padding: "8px 10px", fontSize: "0.78rem" }}>
                      <Truck size={13} style={{ display: "inline", marginRight: "5px" }} aria-hidden="true" />
                      <strong>{so.shipment.carrierName ?? so.shipment.carrierCode}</strong> ·{" "}
                      {so.shipment.trackingNumber} ({so.shipment.shippingStatus})
                    </div>
                  )}
                </div>
              ))}
            </div>

            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Lịch sử trạng thái đơn tổng</span>
              <StatusTimeline
                items={selected.statusHistories.map((h) => ({
                  id: h.historyId,
                  status: h.toStatus,
                  changedAt: h.createdAt,
                  reason: h.reason,
                }))}
                domain="order"
              />
            </div>
          </>
        ) : null}
      </InspectionDrawer>
    </section>
  );
};
