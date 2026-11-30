import React, { useState } from "react";
import { Link, useParams } from "react-router-dom";
import { ArrowLeft, CheckCircle2, CreditCard, MapPin, Store, XCircle } from "lucide-react";
import { ErrorState } from "@/components/common/ErrorState";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import { ROUTES } from "@/constants/routes";
import {
  useCancelOrderMutation,
  useCancelSellerOrderMutation,
  useConfirmReceivedMutation,
  useMyOrderDetail,
  usePayOrderMutation,
} from "@/features/customer/hooks/useOrders";
import { useToast } from "@/hooks/useToast";
import type { PaymentMethod } from "@/types/order";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";
import { OrderTrackingSection } from "@/features/customer/components/OrderTrackingSection";

export const CustomerOrderDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const orderId = Number(id);
  const toast = useToast();

  const { data: order, isLoading, isError, refetch } = useMyOrderDetail(
    Number.isFinite(orderId) ? orderId : null
  );
  const cancelMutation = useCancelOrderMutation();
  const cancelSellerOrderMutation = useCancelSellerOrderMutation();
  const confirmReceivedMutation = useConfirmReceivedMutation();
  const payMutation = usePayOrderMutation();

  const [showCancelModal, setShowCancelModal] = useState(false);
  const [cancelTargetSellerOrderId, setCancelTargetSellerOrderId] = useState<number | null>(null);
  const [cancelReason, setCancelReason] = useState("");
  const [confirmReceivedTargetId, setConfirmReceivedTargetId] = useState<number | null>(null);

  if (isLoading) {
    return (
      <div className="ew-card" style={{ padding: "24px" }}>
        <Skeleton lines={6} height={24} gap={14} />
      </div>
    );
  }

  if (isError || !order) {
    return (
      <ErrorState
        title="Không tìm thấy đơn hàng"
        message="Đơn hàng không tồn tại hoặc bạn không có quyền xem."
        onRetry={() => void refetch()}
      />
    );
  }

  const canPay = order.orderStatus === "PendingPayment";
  const canCancel =
    order.orderStatus !== "Cancelled" &&
    order.orderStatus !== "Expired" &&
    order.orderStatus !== "Completed" &&
    !order.sellerOrders.some((so) =>
      ["Shipped", "Delivered"].includes(so.status)
    );

  const handlePay = async () => {
    const method = (order.payments[0]?.paymentMethod as PaymentMethod | undefined) ?? "BankTransfer";
    try {
      await payMutation.mutateAsync({
        orderId: order.orderId,
        payload: { paymentMethod: method },
      });
      toast.success("Thanh toán đơn hàng thành công!");
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  const handleCancel = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!cancelReason.trim()) {
      toast.error("Vui lòng nhập lý do hủy đơn.");
      return;
    }
    try {
      if (cancelTargetSellerOrderId !== null) {
        await cancelSellerOrderMutation.mutateAsync({
          orderId: order.orderId,
          sellerOrderId: cancelTargetSellerOrderId,
          payload: { reason: cancelReason.trim() },
        });
        toast.success("Đã hủy kiện hàng và giải phóng tồn kho giữ chỗ.");
      } else {
        await cancelMutation.mutateAsync({
          orderId: order.orderId,
          payload: { reason: cancelReason.trim() },
        });
        toast.success("Đã hủy đơn hàng và giải phóng tồn kho giữ chỗ.");
      }
      setShowCancelModal(false);
      setCancelTargetSellerOrderId(null);
      setCancelReason("");
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  const handleConfirmReceived = async () => {
    if (confirmReceivedTargetId === null) return;
    try {
      await confirmReceivedMutation.mutateAsync({
        orderId: order.orderId,
        sellerOrderId: confirmReceivedTargetId,
      });
      toast.success("Đã xác nhận nhận hàng thành công. Cảm ơn bạn!");
      setConfirmReceivedTargetId(null);
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "18px" }}>
      <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", flexWrap: "wrap", gap: "12px" }}>
        <div style={{ display: "flex", alignItems: "center", gap: "12px" }}>
          <Link to={ROUTES.ORDERS}>
            <Button variant="secondary" size="sm" leftIcon={<ArrowLeft size={15} />}>
              Quay lại
            </Button>
          </Link>
          <div>
            <div style={{ display: "flex", alignItems: "center", gap: "10px" }}>
              <h1 style={{ margin: 0, fontSize: "20px" }}>{order.orderCode}</h1>
              <StatusBadge status={order.orderStatus} />
            </div>
            <div style={{ fontSize: "13px", color: "var(--color-muted)" }}>
              Đặt lúc {formatDate(order.createdAt)}
              {order.expiresAt && order.orderStatus === "PendingPayment" && (
                <> • Hết hạn giữ chỗ lúc {formatDate(order.expiresAt)}</>
              )}
            </div>
          </div>
        </div>

        <div style={{ display: "flex", gap: "10px" }}>
          {canPay && (
            <Button
              variant="primary"
              size="md"
              leftIcon={<CreditCard size={16} />}
              loading={payMutation.isPending}
              onClick={() => void handlePay()}
            >
              Thanh toán ngay
            </Button>
          )}
          {canCancel && (
            <Button
              variant="danger"
              size="md"
              leftIcon={<XCircle size={16} />}
              onClick={() => setShowCancelModal(true)}
            >
              Hủy đơn hàng
            </Button>
          )}
        </div>
      </div>

      {/* Tiến trình theo dõi đơn hàng & Bản đồ hành trình */}
      <OrderTrackingSection order={order} />

      {/* Địa chỉ & Tổng tiền */}
      <div className="ew-card" style={{ padding: "18px 20px", display: "grid", gridTemplateColumns: "1fr auto", gap: "20px" }}>
        <div>
          <div style={{ fontWeight: 600, fontSize: "14px", display: "flex", alignItems: "center", gap: "6px", marginBottom: "6px" }}>
            <MapPin size={16} /> Thông tin giao hàng
          </div>
          <div style={{ fontSize: "14px", fontWeight: 500 }}>
            {order.recipientName} • {order.recipientPhone}
          </div>
          <div style={{ fontSize: "13px", color: "var(--color-muted)", marginTop: "2px" }}>
            {order.shippingStreetAddress}, {order.shippingWard}, {order.shippingDistrict}, {order.shippingProvince}
          </div>
          {order.note && (
            <div style={{ fontSize: "13px", color: "var(--color-muted)", marginTop: "6px" }}>
              Ghi chú: {order.note}
            </div>
          )}
          {order.cancelReason && (
            <div style={{ fontSize: "13px", color: "#dc2626", marginTop: "6px" }}>
              Lý do hủy: {order.cancelReason}
            </div>
          )}
        </div>

        <div style={{ textAlign: "right" }}>
          <div style={{ fontSize: "13px", color: "var(--color-muted)" }}>Tổng thanh toán</div>
          <div className="ks-tabular" style={{ fontSize: "22px", fontWeight: 700, color: "var(--color-primary)" }}>
            {formatCurrency(order.totalAmount)}
          </div>
          {order.payments[0] && (
            <div style={{ marginTop: "6px", display: "flex", gap: "6px", justifyContent: "flex-end", alignItems: "center", fontSize: "12px" }}>
              <span>{order.payments[0].paymentMethod}</span>
              <StatusBadge status={order.payments[0].paymentStatus} />
            </div>
          )}
        </div>
      </div>

      {/* Đơn con theo từng Shop */}
      {order.sellerOrders.map((so) => {
        const canCancelPackage =
          order.orderStatus !== "Cancelled" &&
          order.orderStatus !== "Expired" &&
          !["Shipped", "Delivered", "Completed", "Returned", "DeliveryFailed", "Cancelled"].includes(
            so.status
          );
        const canConfirmPackage = so.status === "Delivered";

        return (
          <div key={so.sellerOrderId} className="ks-cart-shop-card">
            <div className="ks-cart-shop-head">
              <div style={{ display: "flex", alignItems: "center", gap: "8px", fontWeight: 600 }}>
                <Store size={16} /> {so.sellerBusinessName}
              </div>
              <div style={{ display: "flex", alignItems: "center", gap: "8px", flexWrap: "wrap" }}>
                <StatusBadge status={so.status} domain="sellerOrder" />
                {canConfirmPackage && (
                  <Button
                    variant="primary"
                    size="sm"
                    leftIcon={<CheckCircle2 size={14} />}
                    onClick={() => setConfirmReceivedTargetId(so.sellerOrderId)}
                  >
                    Đã nhận hàng
                  </Button>
                )}
                {canCancelPackage && (
                  <Button
                    variant="danger"
                    size="sm"
                    leftIcon={<XCircle size={14} />}
                    onClick={() => {
                      setCancelTargetSellerOrderId(so.sellerOrderId);
                      setShowCancelModal(true);
                    }}
                  >
                    Hủy kiện
                  </Button>
                )}
              </div>
            </div>
            <div style={{ padding: "8px 18px" }}>
              {so.items.map((item) => (
                <div
                  key={item.orderItemId}
                  style={{
                    display: "flex",
                    justifyContent: "space-between",
                    padding: "10px 0",
                    borderBottom: "1px solid var(--color-border)",
                  }}
                >
                  <div>
                    <div style={{ fontWeight: 600, fontSize: "14px" }}>{item.productName}</div>
                    <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                      SKU: {item.sku} • SL: {item.quantity} × {formatCurrency(item.unitPrice)}
                    </div>
                  </div>
                  <strong className="ks-tabular">{formatCurrency(item.lineTotal)}</strong>
                </div>
              ))}
              <div style={{ display: "flex", justifyContent: "flex-end", padding: "10px 0", fontSize: "14px" }}>
                <span>
                  Tạm tính shop: <strong className="ks-tabular">{formatCurrency(so.subtotal)}</strong>
                </span>
              </div>
            </div>
          </div>
        );
      })}

      <Modal
        open={showCancelModal}
        title={
          cancelTargetSellerOrderId !== null
            ? "Xác nhận hủy kiện hàng"
            : "Xác nhận hủy đơn hàng"
        }
        onClose={() => {
          setShowCancelModal(false);
          setCancelTargetSellerOrderId(null);
        }}
      >
        <form onSubmit={(e) => void handleCancel(e)} style={{ display: "flex", flexDirection: "column", gap: "12px" }}>
          <FormField label="Lý do hủy" required>
            <Textarea
              required
              rows={3}
              value={cancelReason}
              onChange={(e) => setCancelReason(e.target.value)}
              placeholder="Ví dụ: Đổi ý, muốn đổi địa chỉ giao hàng..."
            />
          </FormField>
          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
            <Button
              type="button"
              variant="secondary"
              onClick={() => {
                setShowCancelModal(false);
                setCancelTargetSellerOrderId(null);
              }}
            >
              Đóng
            </Button>
            <Button
              type="submit"
              variant="danger"
              loading={cancelMutation.isPending || cancelSellerOrderMutation.isPending}
            >
              Xác nhận hủy
            </Button>
          </div>
        </form>
      </Modal>

      <Modal
        open={confirmReceivedTargetId !== null}
        title="Xác nhận đã nhận hàng"
        onClose={() => setConfirmReceivedTargetId(null)}
      >
        <div style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <p style={{ margin: 0, fontSize: "14px", color: "var(--color-text)" }}>
            Bạn xác nhận đã nhận đủ hàng và hài lòng với kiện hàng này? Sau khi xác nhận, đơn hàng sẽ chuyển sang trạng thái <strong>Hoàn thành</strong>.
          </p>
          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
            <Button
              type="button"
              variant="secondary"
              onClick={() => setConfirmReceivedTargetId(null)}
            >
              Chưa nhận được
            </Button>
            <Button
              type="button"
              variant="primary"
              loading={confirmReceivedMutation.isPending}
              onClick={() => void handleConfirmReceived()}
            >
              Đã nhận hàng
            </Button>
          </div>
        </div>
      </Modal>
    </div>
  );
};
