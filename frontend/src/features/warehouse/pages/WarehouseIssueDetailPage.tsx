import React, { useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  ArrowLeft,
  ArrowUpFromLine,
  Barcode,
  CheckCircle2,
  Lock,
  PackageCheck,
  Play,
  ShieldAlert,
  Truck,
  XCircle,
} from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { ReasonActionModal } from "@/components/common/ReasonActionModal";
import { Button } from "@/components/ui/Button";
import { ConfirmDialog } from "@/components/ui/ConfirmDialog";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useToast } from "@/hooks/useToast";
import { warehouseService } from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { ISSUE_TYPE_LABELS } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

export const WarehouseIssueDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isWarehouseManager = hasRole(currentUser, ROLES.WAREHOUSE_MANAGER);
  const issueId = Number(id);

  const [confirmDispatch, setConfirmDispatch] = useState(false);
  const [openCancel, setOpenCancel] = useState(false);

  const issueQuery = useQuery({
    queryKey: ["warehouse", "issue", issueId],
    queryFn: () => warehouseService.getIssueById(issueId),
    enabled: Number.isFinite(issueId) && issueId > 0,
  });

  const approveMutation = useMutation({
    mutationFn: () => warehouseService.approveIssue(issueId),
    onSuccess: (updated) => {
      toast.success(`Đã duyệt phiếu xuất ${updated.issueCode}.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const startPickingMutation = useMutation({
    mutationFn: () => warehouseService.startPickingIssue(issueId),
    onSuccess: (updated) => {
      toast.success(`Bắt đầu soạn hàng cho phiếu ${updated.issueCode}.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
      navigate(`/warehouse/issues/${issueId}/pick`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const dispatchMutation = useMutation({
    mutationFn: () => warehouseService.dispatchIssue(issueId),
    onSuccess: (updated) => {
      toast.success(`Đã xuất kho ${updated.issueCode}, trừ tồn thực & ghi thẻ kho.`);
      setConfirmDispatch(false);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: (reason: string) => warehouseService.cancelIssue(issueId, reason),
    onSuccess: (updated) => {
      toast.success(`Đã hủy phiếu xuất ${updated.issueCode}.`);
      setOpenCancel(false);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  if (issueQuery.isLoading) {
    return (
      <div className="ew-card">
        <div className="ew-card-body">
          <Skeleton lines={6} height={24} />
        </div>
      </div>
    );
  }

  if (issueQuery.isError) {
    return (
      <div className="ew-card">
        <ErrorState
          message={getErrorMessage(issueQuery.error)}
          onRetry={() => issueQuery.refetch()}
        />
      </div>
    );
  }

  const issue = issueQuery.data;

  if (!issue) {
    return (
      <div className="ew-card">
        <EmptyState
          icon={<ArrowUpFromLine size={28} />}
          title="Không tìm thấy phiếu xuất kho"
          description={`Phiếu xuất #${id ?? ""} không tồn tại.`}
          action={
            <Button variant="primary" onClick={() => navigate(ROUTES.WAREHOUSE_ISSUES)}>
              Quay lại danh sách phiếu xuất
            </Button>
          }
        />
      </div>
    );
  }

  const allPicked = issue.details.length > 0 && issue.details.every((d) => d.pickedQuantity >= d.quantity);
  const isSelfCreated = currentUser !== null && issue.createdBy === currentUser.userId;
  const canCancel = ["Draft", "Approved", "Picking", "Packed"].includes(issue.status);

  return (
    <section>
      <Link to={ROUTES.WAREHOUSE_ISSUES} className="ew-back-link">
        <ArrowLeft size={15} aria-hidden="true" />
        <span>Quay lại Danh sách phiếu xuất</span>
      </Link>

      <PageHeader
        title={`Phiếu xuất kho #${issue.issueCode}`}
        subtitle={`${ISSUE_TYPE_LABELS[issue.issueType] ?? issue.issueType} · ${issue.warehouseName}${
          issue.orderCode ? ` · Đơn ${issue.orderCode}` : ""
        }`}
        badge={<StatusBadge status={issue.status} domain="issue" size="md" />}
        actions={
          <>
            {isWarehouseManager && canCancel && (
              <Button
                variant="danger"
                leftIcon={<XCircle size={15} />}
                onClick={() => setOpenCancel(true)}
              >
                Hủy phiếu
              </Button>
            )}

            {isWarehouseManager && issue.status === "Draft" && (
              <Button
                variant="primary"
                leftIcon={isSelfCreated ? <Lock size={15} /> : <CheckCircle2 size={16} />}
                disabled={isSelfCreated}
                loading={approveMutation.isPending}
                onClick={() => approveMutation.mutate()}
              >
                Duyệt phiếu xuất
              </Button>
            )}

            {issue.status === "Approved" && (
              <Button
                variant="primary"
                leftIcon={<Play size={16} />}
                loading={startPickingMutation.isPending}
                onClick={() => startPickingMutation.mutate()}
              >
                Bắt đầu soạn hàng
              </Button>
            )}

            {issue.status === "Picking" && (
              <>
                <Button
                  variant="secondary"
                  leftIcon={<Barcode size={16} />}
                  onClick={() => navigate(`/warehouse/issues/${issue.issueId}/pick`)}
                >
                  Mở màn Quét mã
                </Button>
                <Button
                  variant="primary"
                  leftIcon={<PackageCheck size={16} />}
                  disabled={!allPicked}
                  title={!allPicked ? "Chỉ đóng gói được khi tất cả các dòng đã lấy đủ số lượng" : undefined}
                  onClick={() => navigate(`/warehouse/issues/${issue.issueId}/pack`)}
                >
                  Đóng gói
                </Button>
              </>
            )}

            {isWarehouseManager && issue.status === "Packed" && (
              <Button
                variant="primary"
                leftIcon={<Truck size={16} />}
                onClick={() => setConfirmDispatch(true)}
              >
                Xuất kho (Dispatch · Trừ tồn)
              </Button>
            )}
          </>
        }
      />

      {issue.status === "Draft" && isSelfCreated && (
        <div className="ew-notice ew-notice--warning" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">
            <ShieldAlert size={16} aria-hidden="true" />
            <span>Tách quyền duyệt phiếu xuất (SELF_APPROVAL_NOT_ALLOWED)</span>
          </div>
          Người tạo phiếu xuất ({issue.createdByName ?? `User #${issue.createdBy}`}) không được tự duyệt phiếu của mình theo quy tắc tách quyền. Cần Quản lý kho khác duyệt.
        </div>
      )}

      <div className="ew-split-detail">
        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">Dòng hàng cần lấy (IssueDetails · {issue.details.length})</h2>
          </div>
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Vị trí lấy hàng</th>
                  <th>SKU / Sản phẩm</th>
                  <th className="ew-table__cell--center">Cần lấy</th>
                  <th className="ew-table__cell--center">Đã quét lấy</th>
                  <th>Trạng thái dòng</th>
                </tr>
              </thead>
              <tbody>
                {issue.details.map((d) => {
                  const done = d.pickedQuantity >= d.quantity;
                  return (
                    <tr key={d.issueDetailId}>
                      <td className="ks-tabular" style={{ fontWeight: 800, color: "var(--color-primary)" }}>
                        {d.locationCode}
                      </td>
                      <td>
                        <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {d.productName}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SKU: {d.sku} · Barcode: {d.barcode || "—"}
                        </div>
                      </td>
                      <td className="ew-table__cell--center ks-tabular">{d.quantity}</td>
                      <td className="ew-table__cell--center ks-tabular" style={{ fontWeight: 800 }}>
                        {d.pickedQuantity}
                      </td>
                      <td>
                        <StatusBadge
                          status={done ? "Completed" : "Picking"}
                          labelOverride={done ? "Đã lấy đủ" : "Chưa đủ"}
                        />
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>

        <aside className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">Thông tin chứng từ xuất</h2>
          </div>
          <div className="ew-card-body">
            <div className="ew-info-list">
              <div className="ew-info-row">
                <span className="ew-info-key">Đơn tổng / Đơn con</span>
                <span className="ew-info-val ks-tabular">
                  {issue.orderCode ?? "—"}
                  {issue.sellerOrderId ? ` (#SO-${issue.sellerOrderId})` : ""}
                </span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Kho xuất</span>
                <span className="ew-info-val">{issue.warehouseName}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Người tạo</span>
                <span className="ew-info-val">{issue.createdByName ?? `User #${issue.createdBy}`}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Người duyệt</span>
                <span className="ew-info-val">{issue.approvedByName ?? "Chưa duyệt"}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Người xuất kho</span>
                <span className="ew-info-val">{issue.dispatchedByName ?? "Chưa xuất"}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Ngày tạo</span>
                <span className="ew-info-val ks-tabular">{formatDate(issue.createdAt)}</span>
              </div>
              {issue.dispatchedAt && (
                <div className="ew-info-row">
                  <span className="ew-info-key">Thời điểm xuất</span>
                  <span className="ew-info-val ks-tabular">{formatDate(issue.dispatchedAt)}</span>
                </div>
              )}
              <div className="ew-info-row">
                <span className="ew-info-key">Ghi chú</span>
                <span className="ew-info-val">{issue.note || "—"}</span>
              </div>
            </div>
          </div>
        </aside>
      </div>

      <ConfirmDialog
        open={confirmDispatch}
        onClose={() => setConfirmDispatch(false)}
        title="Xác nhận Xuất kho (Dispatched)"
        description={`Phiếu ${issue.issueCode} sẽ chuyển sang Dispatched. Lúc này hệ thống mới trừ tồn thực (OnHand), tiêu thụ giữ chỗ (Reserved) và ghi Thẻ kho.`}
        confirmText="Xác nhận Xuất kho"
        variant="primary"
        loading={dispatchMutation.isPending}
        onConfirm={() => dispatchMutation.mutate()}
      />

      <ReasonActionModal
        isOpen={openCancel}
        title="Hủy phiếu xuất kho"
        description={`Phiếu xuất ${issue.issueCode} sẽ bị hủy và giải phóng giữ chỗ tồn kho (nếu có).`}
        confirmLabel="Xác nhận hủy phiếu"
        tone="danger"
        requireReason
        reasonLabel="Lý do hủy phiếu xuất"
        onConfirm={async (reason) => {
          await cancelMutation.mutateAsync(reason);
        }}
        onClose={() => setOpenCancel(false)}
      />
    </section>
  );
};
