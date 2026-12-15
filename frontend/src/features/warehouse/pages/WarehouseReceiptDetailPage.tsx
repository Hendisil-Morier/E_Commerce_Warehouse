import React, { useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  ArrowLeft,
  CheckCircle2,
  FileText,
  Lock,
  ShieldAlert,
  XCircle,
} from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { ReasonActionModal } from "@/components/common/ReasonActionModal";
import { Button } from "@/components/ui/Button";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useToast } from "@/hooks/useToast";
import { warehouseService } from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { RECEIPT_TYPE_LABELS } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

export const WarehouseReceiptDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isWarehouseManager = hasRole(currentUser, ROLES.WAREHOUSE_MANAGER);
  const receiptId = Number(id);

  const [modalMode, setModalMode] = useState<"CONFIRM" | "CANCEL" | null>(null);

  const receiptQuery = useQuery({
    queryKey: ["warehouse", "receipt", receiptId],
    queryFn: () => warehouseService.getReceiptById(receiptId),
    enabled: Number.isFinite(receiptId) && receiptId > 0,
  });

  const confirmMutation = useMutation({
    mutationFn: () => warehouseService.confirmReceipt(receiptId),
    onSuccess: (updated) => {
      toast.success(`Đã xác nhận phiếu nhập ${updated.receiptCode} và ghi tồn kho.`);
      setModalMode(null);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: () => warehouseService.cancelReceipt(receiptId),
    onSuccess: (updated) => {
      toast.success(`Đã hủy phiếu nhập Draft ${updated.receiptCode}.`);
      setModalMode(null);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  if (receiptQuery.isLoading) {
    return (
      <div className="ew-card">
        <div className="ew-card-body">
          <Skeleton lines={6} height={24} />
        </div>
      </div>
    );
  }

  if (receiptQuery.isError) {
    return (
      <div className="ew-card">
        <ErrorState
          message={getErrorMessage(receiptQuery.error)}
          onRetry={() => receiptQuery.refetch()}
        />
      </div>
    );
  }

  const receipt = receiptQuery.data;

  if (!receipt) {
    return (
      <div className="ew-card">
        <EmptyState
          icon={<FileText size={28} />}
          title="Không tìm thấy phiếu nhập kho"
          description={`Phiếu nhập #${id ?? ""} không tồn tại.`}
          action={
            <Button variant="primary" onClick={() => navigate(ROUTES.WAREHOUSE_RECEIPTS)}>
              Quay lại danh sách phiếu nhập
            </Button>
          }
        />
      </div>
    );
  }

  const isDraft = receipt.status === "Draft";
  const isSelfCreated = currentUser !== null && receipt.createdBy === currentUser.userId;

  const handleAction = async () => {
    if (modalMode === "CONFIRM") {
      await confirmMutation.mutateAsync();
    } else if (modalMode === "CANCEL") {
      await cancelMutation.mutateAsync();
    }
  };

  return (
    <section>
      <Link to={ROUTES.WAREHOUSE_RECEIPTS} className="ew-back-link">
        <ArrowLeft size={15} aria-hidden="true" />
        <span>Quay lại Danh sách phiếu nhập</span>
      </Link>

      <PageHeader
        title={`Phiếu nhập kho #${receipt.receiptCode}`}
        subtitle={`${RECEIPT_TYPE_LABELS[receipt.receiptType] ?? receipt.receiptType} · ${receipt.warehouseName} · Tạo lúc ${formatDate(receipt.createdAt)}`}
        badge={<StatusBadge status={receipt.status} domain="receipt" size="md" />}
        actions={
          isDraft ? (
            <>
              <Button
                variant="danger"
                leftIcon={<XCircle size={16} />}
                onClick={() => setModalMode("CANCEL")}
              >
                Hủy phiếu Draft
              </Button>
              {isWarehouseManager && (
                <Button
                  variant="primary"
                  leftIcon={isSelfCreated ? <Lock size={16} /> : <CheckCircle2 size={16} />}
                  disabled={isSelfCreated}
                  title={
                    isSelfCreated
                      ? "Người tạo phiếu không được tự xác nhận (SELF_APPROVAL_NOT_ALLOWED)"
                      : undefined
                  }
                  onClick={() => setModalMode("CONFIRM")}
                >
                  Xác nhận nhập kho
                </Button>
              )}
            </>
          ) : undefined
        }
      />

      {isDraft && isSelfCreated && (
        <div className="ew-notice ew-notice--warning" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">
            <ShieldAlert size={16} aria-hidden="true" />
            <span>Nút Xác nhận bị khóa theo quy tắc tách quyền (SELF_APPROVAL_NOT_ALLOWED)</span>
          </div>
          <div>
            Bạn (<strong>{currentUser?.fullName}</strong>) là người tạo phiếu nhập này. Theo ràng buộc{" "}
            quy tắc tách quyền, vui lòng đăng nhập bằng tài khoản Quản lý kho thứ 2 để xác nhận nhập kho.
          </div>
        </div>
      )}

      {receipt.status === "Confirmed" && (
        <div className="ew-notice ew-notice--success" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">
            <CheckCircle2 size={16} aria-hidden="true" />
            <span>Phiếu đã xác nhận nhập kho — Không thể hủy trực tiếp</span>
          </div>
          <div>
            Xác nhận bởi <strong>{receipt.confirmedByName ?? `User #${receipt.confirmedBy}`}</strong> lúc{" "}
            <span className="ks-tabular">{formatDate(receipt.confirmedAt)}</span>. Tồn kho đã được cộng và bút toán đã ghi vào{" "}
            {isWarehouseManager ? (
              <Link to={ROUTES.WAREHOUSE_STOCK_MOVEMENTS} style={{ textDecoration: "underline", fontWeight: 700 }}>
                Thẻ kho
              </Link>
            ) : (
              <strong>Thẻ kho</strong>
            )}
            .
          </div>
        </div>
      )}

      <div className="ew-split-detail">
        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">Chi tiết các dòng hàng nhập ({receipt.details.length})</h2>
          </div>
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Biến thể (SKU / Sản phẩm)</th>
                  <th>Vị trí kệ nhận</th>
                  <th className="ew-table__cell--right">Số lượng nhập</th>
                  <th className="ew-table__cell--right">Đơn giá vốn</th>
                </tr>
              </thead>
              <tbody>
                {receipt.details.map((d) => (
                  <tr key={d.receiptDetailId}>
                    <td>
                      <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                        {d.productName}
                      </div>
                      <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        SKU: {d.sku} · {d.variantName}
                      </div>
                    </td>
                    <td className="ks-tabular" style={{ fontWeight: 700 }}>
                      {d.locationCode}
                    </td>
                    <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 800, color: "var(--color-primary)" }}>
                      +{d.quantity}
                    </td>
                    <td className="ew-table__cell--right ks-tabular">
                      {d.unitCost !== null ? formatCurrency(d.unitCost) : "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        <aside className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">Thông tin chứng từ &amp; Tách quyền</h2>
          </div>
          <div className="ew-card-body">
            <div className="ew-info-list">
              <div className="ew-info-row">
                <span className="ew-info-key">Kho nhận hàng</span>
                <span className="ew-info-val">{receipt.warehouseName}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Nguồn Seller</span>
                <span className="ew-info-val">{receipt.senderSellerName ?? "Không áp dụng"}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Người tạo (CreatedBy)</span>
                <span className="ew-info-val">{receipt.createdByName ?? `User #${receipt.createdBy}`}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Người xác nhận (ConfirmedBy)</span>
                <span className="ew-info-val">{receipt.confirmedByName ?? "Chưa xác nhận"}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Ghi chú</span>
                <span className="ew-info-val">{receipt.note || "—"}</span>
              </div>
            </div>
          </div>
        </aside>
      </div>

      <ReasonActionModal
        isOpen={Boolean(modalMode)}
        title={
          modalMode === "CONFIRM"
            ? "Xác nhận nhập kho (Tăng tồn & Ghi sổ cái)"
            : "Hủy phiếu nhập kho Draft"
        }
        description={
          modalMode === "CONFIRM"
            ? `Phiếu ${receipt.receiptCode} sẽ chuyển sang Confirmed, cộng tồn vào bảng Inventory và ghi bút toán Receipt vào StockMovements. Sau khi xác nhận sẽ không thể hủy.`
            : `Phiếu nháp ${receipt.receiptCode} sẽ bị hủy và không làm thay đổi tồn kho.`
        }
        confirmLabel={modalMode === "CONFIRM" ? "Xác nhận nhập kho" : "Xác nhận hủy phiếu"}
        tone={modalMode === "CONFIRM" ? "primary" : "danger"}
        requireReason={false}
        onConfirm={handleAction}
        onClose={() => setModalMode(null)}
      />
    </section>
  );
};
