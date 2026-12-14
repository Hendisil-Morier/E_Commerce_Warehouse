import React, { useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  ArrowLeft,
  CheckCircle2,
  CreditCard,
  History,
  MapPin,
  Package,
  Truck,
  Warehouse,
  XCircle,
} from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { ReasonActionModal } from "@/components/common/ReasonActionModal";
import { StatusTimeline } from "@/components/common/StatusTimeline";
import { Button } from "@/components/ui/Button";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useToast } from "@/hooks/useToast";
import { operationsApiService } from "@/services/operationsApi.service";
import { PAYMENT_METHOD_LABELS } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

export const SellerOrderDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();
  const sellerOrderId = Number(id);

  const [modalMode, setModalMode] = useState<"CONFIRM" | "CANCEL" | null>(null);

  const orderQuery = useQuery({
    queryKey: ["seller", "order", sellerOrderId],
    queryFn: () => operationsApiService.getSellerOrderById(sellerOrderId),
    enabled: Number.isFinite(sellerOrderId) && sellerOrderId > 0,
  });

  const confirmMutation = useMutation({
    mutationFn: () => operationsApiService.confirmSellerOrder(sellerOrderId),
    onSuccess: () => {
      toast.success(`Đã xác nhận đơn con #SO-${sellerOrderId}. Kho sàn sẽ tiến hành soạn hàng.`);
      setModalMode(null);
      queryClient.invalidateQueries({ queryKey: ["seller"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: (reason: string) => operationsApiService.cancelSellerOrder(sellerOrderId, reason),
    onSuccess: () => {
      toast.success(`Đã hủy đơn con #SO-${sellerOrderId} và nhả giữ chỗ tồn kho.`);
      setModalMode(null);
      queryClient.invalidateQueries({ queryKey: ["seller"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  if (orderQuery.isLoading) {
    return (
      <div className="ew-card">
        <div className="ew-card-body">
          <Skeleton lines={6} height={24} />
        </div>
      </div>
    );
  }

  if (orderQuery.isError) {
    return (
      <div className="ew-card">
        <ErrorState
          message={getErrorMessage(orderQuery.error)}
          onRetry={() => orderQuery.refetch()}
        />
      </div>
    );
  }

  const order = orderQuery.data;

  if (!order) {
    return (
      <div className="ew-card">
        <EmptyState
          icon={<Package size={28} />}
          title="Không tìm thấy đơn con"
          description={`Đơn con mã #${id ?? ""} không tồn tại hoặc không thuộc shop của bạn.`}
          action={
            <Button variant="primary" onClick={() => navigate(ROUTES.SELLER_ORDERS)}>
              Quay lại danh sách đơn hàng
            </Button>
          }
        />
      </div>
    );
  }

  const canConfirm = order.status === "Pending";
  const canCancel = ![
    "Shipped",
    "Delivered",
    "Completed",
    "Cancelled",
    "Returned",
    "DeliveryFailed",
  ].includes(order.status);
  const fullAddress = [
    order.shippingStreetAddress,
    order.shippingWard,
    order.shippingDistrict,
    order.shippingProvince,
  ]
    .filter(Boolean)
    .join(", ");

  const timelineItems = order.statusHistories.map((h) => ({
    id: h.historyId,
    status: h.toStatus,
    changedAt: h.createdAt,
    reason: h.reason,
  }));

  const handleAction = async (reason: string) => {
    if (modalMode === "CONFIRM") {
      await confirmMutation.mutateAsync();
    } else if (modalMode === "CANCEL") {
      await cancelMutation.mutateAsync(reason);
    }
  };

  return (
    <section>
      <Link to={ROUTES.SELLER_ORDERS} className="ew-back-link">
        <ArrowLeft size={15} aria-hidden="true" />
        <span>Quay lại Danh sách đơn hàng (S5)</span>
      </Link>

      <PageHeader
        title={`Đơn con #SO-${order.sellerOrderId}`}
        subtitle={`Đơn tổng: ${order.orderCode} · Đặt lúc ${formatDate(order.createdAt)} · Kho xuất: ${order.warehouseName ?? "Kho sàn"}`}
        badge={<StatusBadge status={order.status} domain="sellerOrder" size="md" />}
        actions={
          <>
            {canCancel && (
              <Button
                variant="danger"
                leftIcon={<XCircle size={16} />}
                onClick={() => setModalMode("CANCEL")}
              >
                Hủy đơn con
              </Button>
            )}
            {canConfirm && (
              <Button
                variant="primary"
                leftIcon={<CheckCircle2 size={16} />}
                onClick={() => setModalMode("CONFIRM")}
              >
                Xác nhận đơn
              </Button>
            )}
          </>
        }
      />

      {order.cancelReason && (
        <div className="ew-notice ew-notice--danger" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">Lý do hủy đơn con</div>
          <div>{order.cancelReason}</div>
        </div>
      )}

      <div className="ew-split-detail">
        <div style={{ display: "flex", flexDirection: "column", gap: "18px" }}>
          <div className="ew-card">
            <div className="ew-card-head">
              <h2 className="ew-card-title">
                <Package size={17} color="var(--color-primary)" aria-hidden="true" />
                <span>Dòng hàng (Bản chụp lúc đặt · {order.items.length})</span>
              </h2>
              <span className="ew-chip ew-chip--sellable">
                <Warehouse size={13} aria-hidden="true" />
                <span>{order.warehouseName ?? "Kho sàn"}</span>
              </span>
            </div>
            <div className="ew-table-scroll">
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>Sản phẩm / SKU bản chụp</th>
                    <th className="ew-table__cell--right">Đơn giá chụp</th>
                    <th className="ew-table__cell--center">Số lượng</th>
                    <th className="ew-table__cell--right">Thành tiền</th>
                  </tr>
                </thead>
                <tbody>
                  {order.items.map((item) => (
                    <tr key={item.orderItemId}>
                      <td>
                        <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {item.productName}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SKU: {item.sku}
                        </div>
                      </td>
                      <td className="ew-table__cell--right ks-tabular">
                        {formatCurrency(item.unitPrice)}
                      </td>
                      <td className="ew-table__cell--center ks-tabular" style={{ fontWeight: 700 }}>
                        x{item.quantity}
                      </td>
                      <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                        {formatCurrency(item.lineTotal)}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="ew-card">
            <div className="ew-card-head">
              <h2 className="ew-card-title">
                <MapPin size={17} color="var(--color-primary)" aria-hidden="true" />
                <span>Người nhận &amp; Địa chỉ giao hàng (Bản chụp)</span>
              </h2>
            </div>
            <div className="ew-card-body">
              <div className="ew-info-list">
                <div className="ew-info-row">
                  <span className="ew-info-key">Người nhận &amp; SĐT</span>
                  <span className="ew-info-val ks-tabular">
                    {order.recipientName} · {order.recipientPhone}
                  </span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Địa chỉ giao hàng</span>
                  <span className="ew-info-val">{fullAddress}</span>
                </div>
              </div>
            </div>
          </div>

          <div className="ew-card">
            <div className="ew-card-head">
              <h2 className="ew-card-title">
                <History size={17} color="var(--color-primary)" aria-hidden="true" />
                <span>Dòng thời gian trạng thái (OrderStatusHistory)</span>
              </h2>
            </div>
            <div className="ew-card-body">
              <StatusTimeline items={timelineItems} domain="sellerOrder" />
            </div>
          </div>
        </div>

        <div style={{ display: "flex", flexDirection: "column", gap: "18px" }}>
          <div className="ew-card">
            <div className="ew-card-head">
              <h2 className="ew-card-title">
                <CreditCard size={17} color="var(--color-primary)" aria-hidden="true" />
                <span>Thanh toán &amp; Giá trị đơn con</span>
              </h2>
            </div>
            <div className="ew-card-body">
              <div className="ew-info-list">
                <div className="ew-info-row">
                  <span className="ew-info-key">Phương thức</span>
                  <span className="ew-info-val">
                    {PAYMENT_METHOD_LABELS[order.paymentMethod] ?? order.paymentMethod}
                  </span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Trạng thái thanh toán</span>
                  <StatusBadge status={order.paymentStatus} />
                </div>
                <div
                  className="ew-info-row ks-tabular"
                  style={{ borderTop: "1px solid var(--color-border)", paddingTop: "12px", marginTop: "4px" }}
                >
                  <strong style={{ color: "var(--color-dark)" }}>Tổng tiền hàng (Subtotal)</strong>
                  <strong style={{ color: "var(--color-primary)", fontSize: "1.2rem" }}>
                    {formatCurrency(order.subtotal)}
                  </strong>
                </div>
              </div>
            </div>
          </div>

          <div className="ew-card">
            <div className="ew-card-head">
              <h2 className="ew-card-title">
                <Truck size={17} color="var(--color-primary)" aria-hidden="true" />
                <span>Điều phối Kho sàn (WMS)</span>
              </h2>
            </div>
            <div className="ew-card-body">
              <div className="ew-notice ew-notice--info">
                Các bước soạn hàng, đóng gói, xuất kho và tạo vận đơn sẽ do <strong>{order.warehouseName ?? "Kho sàn"}</strong> thực hiện sau khi bạn xác nhận đơn.
              </div>
            </div>
          </div>
        </div>
      </div>

      <ReasonActionModal
        isOpen={Boolean(modalMode)}
        title={modalMode === "CONFIRM" ? "Xác nhận đơn con" : "Hủy đơn con của shop"}
        description={
          modalMode === "CONFIRM"
            ? `Xác nhận đơn con #SO-${order.sellerOrderId} (${formatCurrency(order.subtotal)}). Đơn sẽ chuyển sang Đã xác nhận (Confirmed) để Kho sàn soạn hàng.`
            : `Hủy đơn con #SO-${order.sellerOrderId}. Tồn kho đang giữ chỗ tại Kho sàn sẽ được nhả tự động.`
        }
        confirmLabel={modalMode === "CONFIRM" ? "Xác nhận đơn" : "Xác nhận hủy"}
        tone={modalMode === "CONFIRM" ? "primary" : "danger"}
        requireReason={modalMode === "CANCEL"}
        reasonLabel="Lý do hủy đơn con (CancelReason)"
        onConfirm={handleAction}
        onClose={() => setModalMode(null)}
      />
    </section>
  );
};
