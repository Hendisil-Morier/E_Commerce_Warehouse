import React, { useEffect, useMemo, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, Check, CheckCircle2, Copy, MapPin, QrCode, RefreshCw, RotateCcw, Star, Store, XCircle } from "lucide-react";
import { ErrorState } from "@/components/common/ErrorState";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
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
} from "@/features/customer/hooks/useOrders";
import { useToast } from "@/hooks/useToast";
import { orderService, type SePayQrInfoDto } from "@/services/order.service";
import { promotionService } from "@/services/promotion.service";
import { reviewService } from "@/services/review.service";
import type { OrderSellerOrderDto } from "@/types/order";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate, resolveAssetUrl } from "@/utils/formatters";
import { OrderTrackingSection } from "@/features/customer/components/OrderTrackingSection";

export const CustomerOrderDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const orderId = Number(id);
  const toast = useToast();
  const queryClient = useQueryClient();

  const { data: order, isLoading, isError, refetch } = useMyOrderDetail(
    Number.isFinite(orderId) ? orderId : null
  );
  const cancelMutation = useCancelOrderMutation();
  const cancelSellerOrderMutation = useCancelSellerOrderMutation();
  const confirmReceivedMutation = useConfirmReceivedMutation();

  const myReturnsQuery = useQuery({
    queryKey: ["orders", "my-returns"],
    queryFn: () => orderService.getMyReturns({ page: 1, pageSize: 50 }),
    enabled: Number.isFinite(orderId) && orderId > 0,
  });

  const [returnTarget, setReturnTarget] = useState<OrderSellerOrderDto | null>(null);
  const [returnReason, setReturnReason] = useState("");
  const [returnQuantities, setReturnQuantities] = useState<Record<number, number>>({});
  const [returnImages, setReturnImages] = useState<string[]>([]);
  const [uploadingReturnImg, setUploadingReturnImg] = useState(false);

  const createReturnMutation = useMutation({
    mutationFn: () => {
      const items = Object.entries(returnQuantities)
        .map(([itemId, qty]) => ({ orderItemId: Number(itemId), quantity: qty }))
        .filter((x) => x.quantity > 0);
      return orderService.createReturnRequest(returnTarget!.sellerOrderId, {
        reason: returnReason.trim(),
        items,
        imageUrls: returnImages.length > 0 ? returnImages : undefined,
      });
    },
    onSuccess: (created) => {
      toast.success(`Đã gửi yêu cầu trả hàng ${created.requestCode}. Shop sẽ sớm phản hồi.`);
      setReturnTarget(null);
      setReturnReason("");
      setReturnQuantities({});
      setReturnImages([]);
      void queryClient.invalidateQueries({ queryKey: ["orders"] });
      void refetch();
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const handleOpenReturnModal = (so: OrderSellerOrderDto) => {
    setReturnTarget(so);
    setReturnReason("");
    setReturnImages([]);
    const initialQty: Record<number, number> = {};
    for (const item of so.items) {
      initialQty[item.orderItemId] = item.quantity;
    }
    setReturnQuantities(initialQty);
  };

  const handleUploadReturnImage = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    if (returnImages.length >= 5) {
      toast.error("Tối đa 5 ảnh bằng chứng cho mỗi yêu cầu trả hàng.");
      return;
    }
    setUploadingReturnImg(true);
    try {
      const uploaded = await promotionService.uploadEvidenceImage(file);
      setReturnImages((prev) => [...prev, uploaded.url]);
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setUploadingReturnImg(false);
      e.target.value = "";
    }
  };

  const [showCancelModal, setShowCancelModal] = useState(false);
  const [cancelTargetSellerOrderId, setCancelTargetSellerOrderId] = useState<number | null>(null);
  const [cancelReason, setCancelReason] = useState("");
  const [confirmReceivedTargetId, setConfirmReceivedTargetId] = useState<number | null>(null);

  const orderReturns = useMemo(() => {
    const all = myReturnsQuery.data?.items ?? [];
    if (!order) return [];
    const soIds = new Set(order.sellerOrders.map((s) => s.sellerOrderId));
    return all.filter((r) => soIds.has(r.sellerOrderId));
  }, [myReturnsQuery.data, order]);

  const cancelReturnMutation = useMutation({
    mutationFn: (returnRequestId: number) => orderService.cancelReturnRequest(returnRequestId),
    onSuccess: () => {
      toast.success("Đã hủy yêu cầu trả hàng.");
      void queryClient.invalidateQueries({ queryKey: ["orders"] });
      void myReturnsQuery.refetch();
      void refetch();
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });
  const [sePayQr, setSePayQr] = useState<SePayQrInfoDto | null>(null);
  const [sePayLoading, setSePayLoading] = useState(false);
  const [checkingSePay, setCheckingSePay] = useState(false);
  const [copiedField, setCopiedField] = useState<string | null>(null);

  useEffect(() => {
    if (!sePayQr || sePayQr.isPaid) return;

    let cancelled = false;
    const poll = async () => {
      try {
        const latest = await orderService.getSePayQr(sePayQr.orderId);
        if (cancelled) return;
        if (latest.isPaid || latest.orderStatus !== "PendingPayment") {
          setSePayQr(null);
          toast.success("Đã nhận chuyển khoản thành công! Đơn hàng đã được tự động xác nhận.");
          void refetch();
          void queryClient.invalidateQueries({ queryKey: ["orders"] });
        }
      } catch {
        // Bỏ qua lỗi mạng thoáng qua trong lúc polling
      }
    };

    const timer = window.setInterval(() => {
      void poll();
    }, 4000);

    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [sePayQr, queryClient, refetch, toast]);

  // Review state
  const [reviewTarget, setReviewTarget] = useState<{
    orderItemId: number;
    productName: string;
    sku: string;
  } | null>(null);
  const [reviewRating, setReviewRating] = useState(5);
  const [reviewComment, setReviewComment] = useState("");
  const [reviewImages, setReviewImages] = useState<string[]>([]);
  const [uploadingReviewImg, setUploadingReviewImg] = useState(false);
  const [reviewedItemIds, setReviewedItemIds] = useState<number[]>([]);

  const reviewMutation = useMutation({
    mutationFn: () =>
      reviewService.createReview({
        orderItemId: reviewTarget!.orderItemId,
        rating: reviewRating,
        comment: reviewComment.trim() || undefined,
        imageUrls: reviewImages.length > 0 ? reviewImages : undefined,
      }),
    onSuccess: () => {
      if (reviewTarget) {
        setReviewedItemIds((prev) =>
          prev.includes(reviewTarget.orderItemId) ? prev : [...prev, reviewTarget.orderItemId]
        );
      }
      toast.success("Cảm ơn bạn đã gửi đánh giá sản phẩm!");
      setReviewTarget(null);
      setReviewRating(5);
      setReviewComment("");
      setReviewImages([]);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const handleUploadReviewImage = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    if (reviewImages.length >= 5) {
      toast.error("Tối đa 5 ảnh đính kèm cho mỗi đánh giá.");
      return;
    }
    setUploadingReviewImg(true);
    try {
      const uploaded = await promotionService.uploadEvidenceImage(file);
      setReviewImages((prev) => [...prev, uploaded.url]);
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setUploadingReviewImg(false);
      e.target.value = "";
    }
  };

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
      ["Shipped", "Delivered", "Completed", "DeliveryFailed", "Returned"].includes(so.status)
    );

  const handleOpenSePayQr = async () => {
    setSePayLoading(true);
    try {
      const qr = await orderService.getSePayQr(order.orderId);
      if (qr.isPaid) {
        toast.success("Đơn hàng này đã được thanh toán thành công!");
        void refetch();
      } else {
        setSePayQr(qr);
      }
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setSePayLoading(false);
    }
  };

  const handleCheckSePayNow = async () => {
    if (!sePayQr) return;
    setCheckingSePay(true);
    try {
      const latest = await orderService.getSePayQr(sePayQr.orderId);
      if (latest.isPaid || latest.orderStatus !== "PendingPayment") {
        setSePayQr(null);
        toast.success("Đã nhận chuyển khoản thành công! Đơn hàng đã được tự động xác nhận.");
        void refetch();
        void queryClient.invalidateQueries({ queryKey: ["orders"] });
      } else {
        toast.info("Chưa ghi nhận giao dịch mới. Hệ thống vẫn đang tự động kiểm tra.");
      }
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setCheckingSePay(false);
    }
  };

  const handleCopyText = async (field: string, value: string) => {
    try {
      await navigator.clipboard.writeText(value);
      setCopiedField(field);
      window.setTimeout(() => {
        setCopiedField((prev) => (prev === field ? null : prev));
      }, 1800);
    } catch {
      toast.error("Không thể sao chép tự động, vui lòng bôi đen để copy.");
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

        <div style={{ display: "flex", gap: "10px", flexWrap: "wrap" }}>
          {canPay && (
            <Button
              variant="primary"
              size="md"
              leftIcon={<QrCode size={16} />}
              loading={sePayLoading}
              onClick={() => void handleOpenSePayQr()}
            >
              Chuyển khoản VietQR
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
          <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
            Tạm tính: <span className="ks-tabular">{formatCurrency(order.subtotal)}</span>
          </div>
          <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "2px" }}>
            Phí vận chuyển: <span className="ks-tabular">{order.shippingFee > 0 ? formatCurrency(order.shippingFee) : "Miễn phí"}</span>
          </div>
          {order.discountAmount > 0 && (
            <div style={{ fontSize: "12px", color: "#059669", marginTop: "2px" }}>
              Giảm giá: <span className="ks-tabular">-{formatCurrency(order.discountAmount)}</span>
            </div>
          )}
          <div style={{ fontSize: "13px", color: "var(--color-muted)", marginTop: "6px" }}>Tổng thanh toán</div>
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
          order.orderStatus !== "Completed" &&
          !["Shipped", "Delivered", "Completed", "Returned", "DeliveryFailed", "Cancelled"].includes(
            so.status
          );
        const canConfirmPackage = so.status === "Delivered";
        const existingReturn = (myReturnsQuery.data?.items ?? []).find(
          (r) =>
            r.sellerOrderId === so.sellerOrderId &&
            r.status !== "Cancelled" &&
            r.status !== "Rejected"
        );
        const canRequestReturn = so.status === "Delivered" && !existingReturn;

        return (
          <div key={so.sellerOrderId} className="ks-cart-shop-card">
            <div className="ks-cart-shop-head">
              <div style={{ display: "flex", alignItems: "center", gap: "8px", fontWeight: 600 }}>
                <Store size={16} /> {so.sellerBusinessName}
              </div>
              <div style={{ display: "flex", alignItems: "center", gap: "8px", flexWrap: "wrap" }}>
                <StatusBadge status={so.status} domain="sellerOrder" />
                {existingReturn && (
                  <span style={{ fontSize: "12px", color: "#b45309", fontWeight: 600 }}>
                    Trả hàng ({existingReturn.requestCode}): {existingReturn.status}
                  </span>
                )}
                {canRequestReturn && (
                  <Button
                    variant="secondary"
                    size="sm"
                    leftIcon={<RotateCcw size={14} />}
                    onClick={() => handleOpenReturnModal(so)}
                  >
                    Yêu cầu trả hàng
                  </Button>
                )}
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
                  <div style={{ display: "flex", alignItems: "center", gap: "12px" }}>
                    {(so.status === "Delivered" || so.status === "Completed") && (
                      <Button
                        size="sm"
                        variant={reviewedItemIds.includes(item.orderItemId) ? "secondary" : "primary"}
                        leftIcon={<Star size={14} />}
                        disabled={reviewedItemIds.includes(item.orderItemId)}
                        onClick={() => {
                          setReviewTarget({
                            orderItemId: item.orderItemId,
                            productName: item.productName,
                            sku: item.sku,
                          });
                          setReviewRating(5);
                          setReviewComment("");
                          setReviewImages([]);
                        }}
                      >
                        {reviewedItemIds.includes(item.orderItemId) ? "Đã đánh giá" : "Đánh giá"}
                      </Button>
                    )}
                    <strong className="ks-tabular">{formatCurrency(item.lineTotal)}</strong>
                  </div>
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

      {/* Danh sách yêu cầu trả hàng của đơn này */}
      {orderReturns.length > 0 && (
        <div className="ew-card" style={{ padding: "18px 20px", marginBottom: "18px" }}>
          <h3 style={{ margin: "0 0 12px", fontSize: "15px", fontWeight: 700 }}>
            Yêu cầu trả hàng / hoàn tiền ({orderReturns.length})
          </h3>
          <div style={{ display: "flex", flexDirection: "column", gap: "10px" }}>
            {orderReturns.map((rr) => (
              <div
                key={rr.returnRequestId}
                style={{
                  border: "1px solid var(--color-border)",
                  borderRadius: "10px",
                  padding: "12px 14px",
                  display: "flex",
                  justifyContent: "space-between",
                  alignItems: "flex-start",
                  gap: "12px",
                  flexWrap: "wrap",
                }}
              >
                <div style={{ display: "flex", flexDirection: "column", gap: "4px" }}>
                  <div style={{ display: "flex", alignItems: "center", gap: "8px", flexWrap: "wrap" }}>
                    <strong>{rr.requestCode}</strong>
                    <StatusBadge status={rr.status} domain="return" />
                    <span style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                      {formatDate(rr.createdAt)}
                    </span>
                  </div>
                  <div style={{ fontSize: "13px", color: "var(--color-text)" }}>
                    Lý do: {rr.reason}
                  </div>
                  {rr.rejectReason && (
                    <div style={{ fontSize: "12px", color: "#dc2626" }}>
                      Lý do từ chối: {rr.rejectReason}
                    </div>
                  )}
                </div>
                {rr.status === "Requested" && (
                  <Button
                    variant="danger"
                    size="sm"
                    leftIcon={<XCircle size={14} />}
                    loading={cancelReturnMutation.isPending}
                    onClick={() => cancelReturnMutation.mutate(rr.returnRequestId)}
                  >
                    Hủy yêu cầu trả hàng
                  </Button>
                )}
              </div>
            ))}
          </div>
        </div>
      )}

      <Modal
        open={reviewTarget !== null}
        title="Đánh giá sản phẩm đã nhận"
        onClose={() => setReviewTarget(null)}
      >
        {reviewTarget && (
          <form
            onSubmit={(e) => {
              e.preventDefault();
              reviewMutation.mutate();
            }}
            style={{ display: "flex", flexDirection: "column", gap: "14px" }}
          >
            <div style={{ fontSize: "14px" }}>
              <strong>{reviewTarget.productName}</strong>
              <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                SKU: {reviewTarget.sku}
              </div>
            </div>

            <FormField label="Mức độ hài lòng (1–5 sao)" required>
              <div style={{ display: "flex", alignItems: "center", gap: "8px" }}>
                {[1, 2, 3, 4, 5].map((star) => (
                  <button
                    key={star}
                    type="button"
                    onClick={() => setReviewRating(star)}
                    aria-label={`${star} sao`}
                    style={{
                      background: "none",
                      border: "none",
                      cursor: "pointer",
                      padding: "4px",
                      color: star <= reviewRating ? "#f59e0b" : "#cbd5e1",
                    }}
                  >
                    <Star size={26} fill={star <= reviewRating ? "#f59e0b" : "none"} />
                  </button>
                ))}
                <span style={{ fontSize: "13px", fontWeight: 600, color: "#d97706" }}>
                  {reviewRating}/5 sao
                </span>
              </div>
            </FormField>

            <FormField label="Nhận xét chi tiết">
              <Textarea
                rows={4}
                maxLength={1000}
                value={reviewComment}
                onChange={(e) => setReviewComment(e.target.value)}
                placeholder="Chia sẻ trải nghiệm thực tế về chất lượng, đóng gói và giao hàng..."
              />
            </FormField>

            <FormField label={`Ảnh bằng chứng thực tế (${reviewImages.length}/5)`}>
              <div style={{ display: "flex", flexDirection: "column", gap: "8px" }}>
                <input
                  type="file"
                  accept="image/png,image/jpeg,image/webp"
                  disabled={uploadingReviewImg || reviewImages.length >= 5}
                  onChange={(e) => void handleUploadReviewImage(e)}
                />
                {reviewImages.length > 0 && (
                  <div style={{ display: "flex", gap: "8px", flexWrap: "wrap" }}>
                    {reviewImages.map((url, idx) => (
                      <div key={idx} style={{ position: "relative", width: "64px", height: "64px" }}>
                        <img
                          src={resolveAssetUrl(url)}
                          alt={`Ảnh ${idx + 1}`}
                          style={{ width: "100%", height: "100%", objectFit: "cover", borderRadius: "8px", border: "1px solid var(--color-border)" }}
                        />
                        <button
                          type="button"
                          onClick={() => setReviewImages((prev) => prev.filter((_, i) => i !== idx))}
                          style={{
                            position: "absolute",
                            top: "-6px",
                            right: "-6px",
                            width: "20px",
                            height: "20px",
                            borderRadius: "999px",
                            background: "#dc2626",
                            color: "#fff",
                            border: "none",
                            cursor: "pointer",
                            fontSize: "11px",
                          }}
                        >
                          ×
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </FormField>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
              <Button type="button" variant="secondary" onClick={() => setReviewTarget(null)}>
                Đóng
              </Button>
              <Button type="submit" variant="primary" loading={reviewMutation.isPending}>
                Gửi đánh giá
              </Button>
            </div>
          </form>
        )}
      </Modal>

      <Modal
        open={sePayQr !== null}
        title="Chuyển khoản ngân hàng VietQR (Tự động xác nhận)"
        onClose={() => setSePayQr(null)}
      >
        {sePayQr && (
          <div style={{ display: "flex", flexDirection: "column", gap: "16px" }}>
            <div style={{ textAlign: "center" }}>
              <div
                style={{
                  display: "inline-block",
                  padding: "12px",
                  background: "#ffffff",
                  borderRadius: "12px",
                  border: "1px solid var(--color-border)",
                }}
              >
                <img
                  src={sePayQr.qrImageUrl}
                  alt={`Mã VietQR thanh toán đơn ${sePayQr.orderCode}`}
                  style={{ width: "240px", height: "240px", objectFit: "contain", display: "block" }}
                />
              </div>
              <div style={{ fontSize: "13px", color: "var(--color-muted)", marginTop: "8px" }}>
                Mở ứng dụng ngân hàng bất kỳ và quét mã QR trên. Số tiền và nội dung đã được điền sẵn.
              </div>
            </div>

            <div
              style={{
                border: "1px solid var(--color-border)",
                borderRadius: "10px",
                padding: "12px 14px",
                display: "flex",
                flexDirection: "column",
                gap: "10px",
                fontSize: "13px",
              }}
            >
              <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
                <span style={{ color: "var(--color-muted)" }}>Ngân hàng</span>
                <strong>{sePayQr.bankCode}</strong>
              </div>

              {sePayQr.accountName && (
                <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
                  <span style={{ color: "var(--color-muted)" }}>Chủ tài khoản</span>
                  <strong>{sePayQr.accountName}</strong>
                </div>
              )}

              <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: "8px" }}>
                <span style={{ color: "var(--color-muted)" }}>Số tài khoản</span>
                <div style={{ display: "flex", alignItems: "center", gap: "6px" }}>
                  <strong className="ks-tabular">{sePayQr.accountNumber}</strong>
                  <Button
                    type="button"
                    size="sm"
                    variant="secondary"
                    onClick={() => void handleCopyText("account", sePayQr.accountNumber)}
                    leftIcon={copiedField === "account" ? <Check size={13} /> : <Copy size={13} />}
                  >
                    {copiedField === "account" ? "Đã chép" : "Chép"}
                  </Button>
                </div>
              </div>

              <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: "8px" }}>
                <span style={{ color: "var(--color-muted)" }}>Số tiền chính xác</span>
                <div style={{ display: "flex", alignItems: "center", gap: "6px" }}>
                  <strong className="ks-tabular" style={{ color: "var(--color-primary)", fontSize: "15px" }}>
                    {formatCurrency(sePayQr.amount)}
                  </strong>
                  <Button
                    type="button"
                    size="sm"
                    variant="secondary"
                    onClick={() => void handleCopyText("amount", String(Math.round(sePayQr.amount)))}
                    leftIcon={copiedField === "amount" ? <Check size={13} /> : <Copy size={13} />}
                  >
                    {copiedField === "amount" ? "Đã chép" : "Chép"}
                  </Button>
                </div>
              </div>

              <div
                style={{
                  display: "flex",
                  justifyContent: "space-between",
                  alignItems: "center",
                  gap: "8px",
                  paddingTop: "8px",
                  borderTop: "1px dashed var(--color-border)",
                }}
              >
                <span style={{ color: "var(--color-muted)" }}>Nội dung CK (bắt buộc)</span>
                <div style={{ display: "flex", alignItems: "center", gap: "6px" }}>
                  <code
                    style={{
                      padding: "3px 8px",
                      borderRadius: "6px",
                      background: "var(--color-surface-2, #f1f5f9)",
                      fontWeight: 700,
                      color: "#b45309",
                    }}
                  >
                    {sePayQr.transferContent}
                  </code>
                  <Button
                    type="button"
                    size="sm"
                    variant="secondary"
                    onClick={() => void handleCopyText("content", sePayQr.transferContent)}
                    leftIcon={copiedField === "content" ? <Check size={13} /> : <Copy size={13} />}
                  >
                    {copiedField === "content" ? "Đã chép" : "Chép"}
                  </Button>
                </div>
              </div>
            </div>

            <div
              style={{
                padding: "10px 12px",
                borderRadius: "8px",
                background: "#eff6ff",
                color: "#1d4ed8",
                fontSize: "12px",
                lineHeight: 1.5,
              }}
            >
              Hệ thống đang tự động kiểm tra giao dịch mỗi 4 giây. Vui lòng giữ đúng{" "}
              <strong>số tiền</strong> và <strong>nội dung chuyển khoản</strong> để đơn tự động chuyển sang{" "}
              <strong>Đã xác nhận</strong> ngay sau khi tiền vào ngân hàng.
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
              <Button
                type="button"
                variant="secondary"
                leftIcon={<RefreshCw size={14} />}
                loading={checkingSePay}
                onClick={() => void handleCheckSePayNow()}
              >
                Kiểm tra ngay
              </Button>
              <Button type="button" variant="primary" onClick={() => setSePayQr(null)}>
                Đóng
              </Button>
            </div>
          </div>
        )}
      </Modal>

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

      <Modal
        open={returnTarget !== null}
        title={returnTarget ? `Yêu cầu trả hàng · ${returnTarget.sellerBusinessName}` : "Yêu cầu trả hàng"}
        onClose={() => setReturnTarget(null)}
      >
        {returnTarget && (
          <form
            onSubmit={(e) => {
              e.preventDefault();
              const hasItem = Object.values(returnQuantities).some((q) => q > 0);
              if (!hasItem) {
                toast.error("Vui lòng chọn ít nhất 1 sản phẩm với số lượng > 0.");
                return;
              }
              if (!returnReason.trim()) {
                toast.error("Vui lòng nhập lý do trả hàng.");
                return;
              }
              createReturnMutation.mutate();
            }}
            style={{ display: "flex", flexDirection: "column", gap: "14px" }}
          >
            <FormField label="Chọn sản phẩm và số lượng cần trả" required>
              <div style={{ display: "flex", flexDirection: "column", gap: "8px" }}>
                {returnTarget.items.map((item) => (
                  <div
                    key={item.orderItemId}
                    style={{
                      display: "flex",
                      justifyContent: "space-between",
                      alignItems: "center",
                      gap: "12px",
                      padding: "8px 10px",
                      borderRadius: "8px",
                      border: "1px solid var(--color-border)",
                    }}
                  >
                    <div style={{ flex: 1 }}>
                      <div style={{ fontWeight: 600, fontSize: "13px" }}>{item.productName}</div>
                      <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                        SKU: {item.sku} · Đã mua: {item.quantity}
                      </div>
                    </div>
                    <div style={{ width: "86px" }}>
                      <Input
                        type="number"
                        min={0}
                        max={item.quantity}
                        value={String(returnQuantities[item.orderItemId] ?? 0)}
                        onChange={(e) => {
                          const v = Math.max(0, Math.min(item.quantity, Number(e.target.value) || 0));
                          setReturnQuantities((prev) => ({ ...prev, [item.orderItemId]: v }));
                        }}
                      />
                    </div>
                  </div>
                ))}
              </div>
            </FormField>

            <FormField label="Lý do trả hàng / hoàn tiền" required>
              <Textarea
                required
                rows={3}
                value={returnReason}
                onChange={(e) => setReturnReason(e.target.value)}
                placeholder="Mô tả rõ tình trạng sản phẩm (lỗi kỹ thuật, sai mẫu, hư hỏng khi vận chuyển...)"
              />
            </FormField>

            <FormField label="Ảnh bằng chứng (tối đa 5 ảnh)">
              <input
                type="file"
                accept="image/jpeg,image/png,image/webp"
                disabled={uploadingReturnImg || returnImages.length >= 5}
                onChange={(e) => void handleUploadReturnImage(e)}
              />
              {returnImages.length > 0 && (
                <div style={{ display: "flex", gap: "8px", flexWrap: "wrap", marginTop: "8px" }}>
                  {returnImages.map((url, idx) => (
                    <div key={`${url}-${idx}`} style={{ position: "relative" }}>
                      <img
                        src={resolveAssetUrl(url)}
                        alt={`Bằng chứng ${idx + 1}`}
                        style={{ width: "64px", height: "64px", objectFit: "cover", borderRadius: "6px", border: "1px solid var(--color-border)" }}
                      />
                      <button
                        type="button"
                        onClick={() => setReturnImages((prev) => prev.filter((_, i) => i !== idx))}
                        style={{
                          position: "absolute",
                          top: "-6px",
                          right: "-6px",
                          width: "20px",
                          height: "20px",
                          borderRadius: "50%",
                          border: "none",
                          background: "#dc2626",
                          color: "#fff",
                          cursor: "pointer",
                          fontSize: "12px",
                          lineHeight: 1,
                        }}
                        aria-label="Xóa ảnh"
                      >
                        ×
                      </button>
                    </div>
                  ))}
                </div>
              )}
            </FormField>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
              <Button type="button" variant="secondary" onClick={() => setReturnTarget(null)}>
                Đóng
              </Button>
              <Button type="submit" variant="primary" loading={createReturnMutation.isPending}>
                Gửi yêu cầu trả hàng
              </Button>
            </div>
          </form>
        )}
      </Modal>
    </div>
  );
};
