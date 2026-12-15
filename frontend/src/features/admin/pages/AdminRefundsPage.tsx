import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  BadgeDollarSign,
  CheckCircle2,
  Eye,
  Send,
  ShieldAlert,
  XCircle,
} from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { InspectionDrawer } from "@/components/common/InspectionDrawer";
import { PageHeader } from "@/components/common/PageHeader";
import { ReasonActionModal } from "@/components/common/ReasonActionModal";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useToast } from "@/hooks/useToast";
import { operationsApiService, type RefundApiDto } from "@/services/operationsApi.service";
import type { RefundStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

const HIGH_VALUE_THRESHOLD_VND = 5_000_000;

const REFUND_TABS: Array<{ value: "ALL" | RefundStatus; label: string }> = [
  { value: "Pending", label: "Chờ xử lý (Pending)" },
  { value: "Approved", label: "Đã duyệt chờ chuyển" },
  { value: "Completed", label: "Đã hoàn tiền" },
  { value: "Rejected", label: "Từ chối" },
  { value: "ALL", label: "Tất cả" },
];

export const AdminRefundsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [statusFilter, setStatusFilter] = useState<"ALL" | RefundStatus>("Pending");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [actionModal, setActionModal] = useState<{
    type: "APPROVE" | "REJECT" | "COMPLETE";
    record: RefundApiDto;
  } | null>(null);

  const refundsQuery = useQuery({
    queryKey: ["admin", "refunds", { statusFilter, page, pageSize }],
    queryFn: () =>
      operationsApiService.getAdminRefunds({
        status: statusFilter !== "ALL" ? statusFilter : undefined,
        page,
        pageSize,
      }),
  });

  const approveMutation = useMutation({
    mutationFn: (id: number) => operationsApiService.approveRefund(id),
    onSuccess: (updated) => {
      toast.success(`Đã phê duyệt lệnh hoàn tiền #RF-${updated.refundId}.`);
      setActionModal(null);
      queryClient.invalidateQueries({ queryKey: ["admin"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const rejectMutation = useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) =>
      operationsApiService.rejectRefund(id, reason),
    onSuccess: (updated) => {
      toast.success(`Đã từ chối lệnh hoàn tiền #RF-${updated.refundId}.`);
      setActionModal(null);
      queryClient.invalidateQueries({ queryKey: ["admin"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const completeMutation = useMutation({
    mutationFn: (id: number) => operationsApiService.completeRefund(id),
    onSuccess: (updated) => {
      toast.success(`Đã hoàn tất chuyển tiền cho lệnh #RF-${updated.refundId}.`);
      setActionModal(null);
      queryClient.invalidateQueries({ queryKey: ["admin"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const refunds = useMemo(
    () => refundsQuery.data?.items ?? [],
    [refundsQuery.data]
  );

  const filtered = useMemo(
    () =>
      statusFilter === "ALL"
        ? refunds
        : refunds.filter((r) => r.refundStatus === statusFilter),
    [refunds, statusFilter]
  );

  const selected = refunds.find((r) => r.refundId === selectedId) ?? null;

  const handleConfirmAction = async (reason: string) => {
    if (!actionModal) return;
    if (actionModal.type === "APPROVE") {
      await approveMutation.mutateAsync(actionModal.record.refundId);
    } else if (actionModal.type === "REJECT") {
      await rejectMutation.mutateAsync({ id: actionModal.record.refundId, reason });
    } else {
      await completeMutation.mutateAsync(actionModal.record.refundId);
    }
  };

  return (
    <section>
      <PageHeader
        title="Quản lý hoàn tiền"
        subtitle="Đối soát số đã thanh toán, số đã hoàn và hạn mức còn được hoàn. Yêu cầu xác nhận kép cho giao dịch từ 5.000.000₫ trở lên."
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc trạng thái hoàn tiền">
        {REFUND_TABS.map((tab) => {
          const active = statusFilter === tab.value;
          const count =
            tab.value === "ALL"
              ? refunds.length
              : refunds.filter((r) => r.refundStatus === tab.value).length;
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={active}
              className={`ew-tab-btn ${active ? "ew-tab-btn--active" : ""}`}
              onClick={() => setStatusFilter(tab.value)}
            >
              <span>{tab.label}</span>
              <span className="ew-tab-count ks-tabular">{count}</span>
            </button>
          );
        })}
      </div>

      {refundsQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : refundsQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(refundsQuery.error)}
            onRetry={() => refundsQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<BadgeDollarSign size={28} />}
            title="Không có yêu cầu hoàn tiền nào ở trạng thái này"
            description="Chuyển tab trạng thái khác để xem các lệnh hoàn tiền đã xử lý."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã hoàn tiền / Đơn gốc</th>
                  <th>Lý do hoàn tiền</th>
                  <th className="ew-table__cell--right">Số tiền hoàn</th>
                  <th>Ngày yêu cầu</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Xử lý</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((rf) => {
                  const highValue = rf.amount >= HIGH_VALUE_THRESHOLD_VND;
                  return (
                    <tr key={rf.refundId}>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 800, color: "var(--color-dark)" }}>
                          #RF-{rf.refundId}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {rf.orderCode}
                          {rf.returnRequestCode ? ` · ${rf.returnRequestCode}` : ""}
                        </div>
                      </td>
                      <td style={{ maxWidth: "300px" }}>{rf.reason || "—"}</td>
                      <td className="ew-table__cell--right ks-tabular">
                        <div style={{ fontWeight: 800, color: "var(--color-danger)" }}>
                          {formatCurrency(rf.amount)}
                        </div>
                        {highValue && (
                          <div style={{ fontSize: "0.72rem", color: "var(--color-warning)", fontWeight: 600 }}>
                            Xác nhận kép
                          </div>
                        )}
                      </td>
                      <td className="ks-tabular" style={{ fontSize: "0.82rem", whiteSpace: "nowrap" }}>
                        {formatDate(rf.createdAt)}
                      </td>
                      <td>
                        <StatusBadge status={rf.refundStatus} domain="refund" />
                      </td>
                      <td className="ew-table__cell--right">
                        <div style={{ display: "inline-flex", gap: "6px" }}>
                          {rf.refundStatus === "Approved" && (
                            <Button
                              variant="primary"
                              size="sm"
                              leftIcon={<Send size={13} />}
                              onClick={() => setActionModal({ type: "COMPLETE", record: rf })}
                            >
                              Hoàn thành
                            </Button>
                          )}
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Eye size={14} />}
                            onClick={() => setSelectedId(rf.refundId)}
                          >
                            Đối soát
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {refundsQuery.data && refundsQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={refundsQuery.data.page}
                pageSize={refundsQuery.data.pageSize}
                totalItems={refundsQuery.data.totalItems}
                totalPages={refundsQuery.data.totalPages}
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
        isOpen={Boolean(selected)}
        title={selected ? `Đối soát hoàn tiền #RF-${selected.refundId}` : ""}
        subtitle={selected ? `Đơn ${selected.orderCode} · Payment #${selected.paymentId}` : undefined}
        headerBadge={
          selected ? (
            <StatusBadge status={selected.refundStatus} domain="refund" size="md" />
          ) : undefined
        }
        onClose={() => setSelectedId(null)}
        footer={
          selected && selected.refundStatus === "Pending" ? (() => {
            const exceedsPaid =
              selected.amount > selected.paymentAmount - selected.totalRefundedOnPayment;
            return (
              <div className="ew-drawer__actions-grid">
                <Button
                  variant="danger"
                  leftIcon={<XCircle size={15} />}
                  onClick={() => setActionModal({ type: "REJECT", record: selected })}
                >
                  Từ chối hoàn tiền
                </Button>
                <Button
                  variant="primary"
                  disabled={exceedsPaid}
                  title={
                    exceedsPaid
                      ? "Số tiền hoàn vượt hạn mức còn lại (REFUND_EXCEEDS_PAID)"
                      : undefined
                  }
                  leftIcon={<CheckCircle2 size={15} />}
                  onClick={() => setActionModal({ type: "APPROVE", record: selected })}
                >
                  Duyệt hoàn tiền
                </Button>
              </div>
            );
          })() : selected && selected.refundStatus === "Approved" ? (
            <Button
              variant="primary"
              fullWidth
              leftIcon={<Send size={15} />}
              onClick={() => setActionModal({ type: "COMPLETE", record: selected })}
            >
              Xác nhận Đã chuyển tiền (Complete)
            </Button>
          ) : undefined
        }
      >
        {selected && (() => {
          const remainingRefundable =
            selected.paymentAmount - selected.totalRefundedOnPayment;
          const exceeds = selected.amount > remainingRefundable;
          return (
            <>
              <div className="ew-drawer__section">
                <span className="ew-drawer__section-title">
                  Đối soát hạn mức thanh toán (Chống REFUND_EXCEEDS_PAID)
                </span>
                <div className="ew-stat-pair ew-stat-pair--3 ks-tabular">
                  <div className="ew-stat-tile">
                    <div className="ew-stat-tile__value" style={{ fontSize: "1rem" }}>
                      {formatCurrency(selected.paymentAmount)}
                    </div>
                    <div className="ew-stat-tile__label">Đã thanh toán</div>
                  </div>
                  <div className="ew-stat-tile">
                    <div className="ew-stat-tile__value" style={{ fontSize: "1rem" }}>
                      {formatCurrency(selected.totalRefundedOnPayment)}
                    </div>
                    <div className="ew-stat-tile__label">Đã hoàn trước đó</div>
                  </div>
                  <div className="ew-stat-tile">
                    <div
                      className="ew-stat-tile__value"
                      style={{ fontSize: "1rem", color: "var(--color-primary)" }}
                    >
                      {formatCurrency(remainingRefundable)}
                    </div>
                    <div className="ew-stat-tile__label">Còn được hoàn tối đa</div>
                  </div>
                </div>

                <div
                  className={`ew-notice ${exceeds ? "ew-notice--danger" : "ew-notice--info"}`}
                >
                  <div className="ew-notice__head">
                    <ShieldAlert size={15} aria-hidden="true" />
                    <span>
                      Số tiền yêu cầu hoàn lần này: {formatCurrency(selected.amount)}
                    </span>
                  </div>
                  {exceeds
                    ? "Cảnh báo: Vượt quá số tiền còn được hoàn (REFUND_EXCEEDS_PAID)!"
                    : "Hợp lệ — nằm trong hạn mức đã thanh toán của giao dịch."}
                </div>
              </div>

              <div className="ew-drawer__section">
                <span className="ew-drawer__section-title">Chi tiết yêu cầu</span>
                <div className="ew-info-list">
                  <div className="ew-info-row">
                    <span className="ew-info-key">Đơn hàng</span>
                    <span className="ew-info-val ks-tabular">{selected.orderCode}</span>
                  </div>
                  <div className="ew-info-row">
                    <span className="ew-info-key">Phiếu trả hàng</span>
                    <span className="ew-info-val ks-tabular">{selected.returnRequestCode ?? "—"}</span>
                  </div>
                  <div className="ew-info-row">
                    <span className="ew-info-key">Lý do hoàn</span>
                    <span className="ew-info-val">{selected.reason || "—"}</span>
                  </div>
                  <div className="ew-info-row">
                    <span className="ew-info-key">Ngày hoàn thành (ProcessedAt)</span>
                    <span className="ew-info-val ks-tabular">
                      {selected.processedAt ? formatDate(selected.processedAt) : "Chưa chuyển tiền"}
                    </span>
                  </div>
                </div>
              </div>
            </>
          );
        })()}
      </InspectionDrawer>

      <ReasonActionModal
        isOpen={Boolean(actionModal)}
        title={
          actionModal?.type === "APPROVE"
            ? "Phê duyệt yêu cầu hoàn tiền"
            : actionModal?.type === "COMPLETE"
              ? "Xác nhận đã hoàn tất chuyển tiền (Complete)"
              : "Từ chối yêu cầu hoàn tiền"
        }
        description={
          actionModal
            ? `Lệnh #RF-${actionModal.record.refundId} (${actionModal.record.orderCode}) — Số tiền ${formatCurrency(actionModal.record.amount)}.`
            : ""
        }
        confirmLabel={
          actionModal?.type === "APPROVE"
            ? "Duyệt hoàn tiền"
            : actionModal?.type === "COMPLETE"
              ? "Đánh dấu Hoàn thành"
              : "Xác nhận từ chối"
        }
        tone={actionModal?.type === "REJECT" ? "danger" : "primary"}
        requireReason={actionModal?.type === "REJECT"}
        reasonLabel="Lý do từ chối hoàn tiền"
        requireDoubleConfirm={
          actionModal?.type === "APPROVE" &&
          actionModal.record.amount >= HIGH_VALUE_THRESHOLD_VND
        }
        doubleConfirmLabel="Xác nhận kép: Khoản hoàn tiền ≥ 5.000.000₫ đã được đối soát đủ giao dịch Payments và biên bản trả hàng."
        onConfirm={handleConfirmAction}
        onClose={() => setActionModal(null)}
      />
    </section>
  );
};
