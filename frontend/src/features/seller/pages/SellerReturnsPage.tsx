import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, Eye, RotateCcw, XCircle } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { InspectionDrawer } from "@/components/common/InspectionDrawer";
import { PageHeader } from "@/components/common/PageHeader";
import { ReasonActionModal } from "@/components/common/ReasonActionModal";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useToast } from "@/hooks/useToast";
import { useUrlFilters } from "@/hooks/useUrlFilters";
import { operationsApiService } from "@/services/operationsApi.service";
import type { ReturnRequestApiDto } from "@/services/warehouse.service";
import type { ReturnStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

const RETURN_TABS: Array<{ value: "ALL" | ReturnStatus; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Requested", label: "Chờ duyệt" },
  { value: "Approved", label: "Đã duyệt" },
  { value: "ItemsReceived", label: "Kho đã nhận" },
  { value: "Inspected", label: "Đã kiểm hàng" },
  { value: "Completed", label: "Hoàn tất" },
  { value: "Rejected", label: "Từ chối" },
];

export const SellerReturnsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const { filters, setFilter, resetFilters } = useUrlFilters({
    defaults: { status: "ALL", q: "" },
  });

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const returnsQuery = useQuery({
    queryKey: ["seller", "returns", { status: filters.status, search: filters.q.trim(), page, pageSize }],
    queryFn: () =>
      operationsApiService.getReturns({
        status: filters.status !== "ALL" ? filters.status : undefined,
        search: filters.q.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const approveMutation = useMutation({
    mutationFn: (id: number) => operationsApiService.approveReturn(id),
    onSuccess: (updated) => {
      toast.success(`Đã duyệt yêu cầu trả hàng ${updated.requestCode}.`);
      setActionModal(null);
      queryClient.invalidateQueries({ queryKey: ["seller"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const rejectMutation = useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) =>
      operationsApiService.rejectReturn(id, reason),
    onSuccess: (updated) => {
      toast.success(`Đã từ chối yêu cầu trả hàng ${updated.requestCode}.`);
      setActionModal(null);
      queryClient.invalidateQueries({ queryKey: ["seller"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [actionModal, setActionModal] = useState<{
    type: "APPROVE" | "REJECT";
    record: ReturnRequestApiDto;
  } | null>(null);

  const myReturns = useMemo(
    () => returnsQuery.data?.items ?? [],
    [returnsQuery.data]
  );

  const filtered = useMemo(() => {
    if (filters.status === "ALL") return myReturns;
    return myReturns.filter((r) => r.status === filters.status);
  }, [myReturns, filters.status]);

  const selected = myReturns.find((r) => r.returnRequestId === selectedId) ?? null;

  const handleConfirmModal = async (reason: string) => {
    if (!actionModal) return;
    if (actionModal.type === "APPROVE") {
      await approveMutation.mutateAsync(actionModal.record.returnRequestId);
    } else {
      await rejectMutation.mutateAsync({ id: actionModal.record.returnRequestId, reason });
    }
  };

  return (
    <section>
      <PageHeader
        title="Quản lý trả hàng"
        subtitle="Xem yêu cầu trả hàng từ khách thuộc các đơn của shop, thực hiện Duyệt hoặc Từ chối khi đang chờ xử lý."
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc trạng thái trả hàng">
        {RETURN_TABS.map((tab) => {
          const isActive = filters.status === tab.value;
          const count =
            tab.value === "ALL"
              ? myReturns.length
              : myReturns.filter((r) => r.status === tab.value).length;
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={isActive}
              className={`ew-tab-btn ${isActive ? "ew-tab-btn--active" : ""}`}
              onClick={() => setFilter("status", tab.value)}
            >
              <span>{tab.label}</span>
              <span className="ew-tab-count ks-tabular">{count}</span>
            </button>
          );
        })}
      </div>

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={filters.q}
            onChange={(val) => setFilter("q", val)}
            placeholder="Tìm theo mã RMA, mã đơn, tên khách hoặc lý do..."
            ariaLabel="Tìm kiếm yêu cầu trả hàng"
          />
        </div>
        {(filters.status !== "ALL" || filters.q !== "") && (
          <Button variant="secondary" size="sm" leftIcon={<RotateCcw size={14} />} onClick={resetFilters}>
            Đặt lại
          </Button>
        )}
      </div>

      {returnsQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : returnsQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(returnsQuery.error)}
            onRetry={() => returnsQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<RotateCcw size={28} />}
            title="Chưa có yêu cầu trả hàng phù hợp"
            description="Các yêu cầu hoàn trả từ khách hàng thuộc đơn đã giao của shop sẽ xuất hiện tại đây."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã yêu cầu / Đơn gốc</th>
                  <th>Khách hàng &amp; Dòng hàng trả</th>
                  <th>Lý do trả hàng</th>
                  <th>Ngày gửi</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((item) => (
                  <tr key={item.returnRequestId}>
                    <td>
                      <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                        {item.requestCode}
                      </div>
                      <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        {item.orderCode} (#SO-{item.sellerOrderId})
                      </div>
                    </td>
                    <td>
                      <div style={{ fontWeight: 600, color: "var(--color-dark)" }}>{item.customerName}</div>
                      <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        {item.items.map((it) => `${it.sku} (x${it.quantity})`).join(", ")}
                      </div>
                    </td>
                    <td style={{ maxWidth: "320px" }}>{item.reason}</td>
                    <td className="ks-tabular" style={{ whiteSpace: "nowrap", fontSize: "0.82rem" }}>
                      {formatDate(item.createdAt)}
                    </td>
                    <td>
                      <StatusBadge status={item.status} domain="return" />
                    </td>
                    <td className="ew-table__cell--right">
                      <Button
                        variant="secondary"
                        size="sm"
                        leftIcon={<Eye size={14} />}
                        onClick={() => setSelectedId(item.returnRequestId)}
                      >
                        Xem chi tiết
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {returnsQuery.data && returnsQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={returnsQuery.data.page}
                pageSize={returnsQuery.data.pageSize}
                totalItems={returnsQuery.data.totalItems}
                totalPages={returnsQuery.data.totalPages}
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
        title={selected ? `Yêu cầu trả hàng ${selected.requestCode}` : ""}
        subtitle={
          selected
            ? `Đơn ${selected.orderCode} · Gửi lúc ${formatDate(selected.createdAt)}`
            : undefined
        }
        headerBadge={
          selected ? <StatusBadge status={selected.status} domain="return" size="md" /> : undefined
        }
        onClose={() => setSelectedId(null)}
        footer={
          selected && selected.status === "Requested" ? (
            <div className="ew-drawer__actions-grid">
              <Button
                variant="danger"
                leftIcon={<XCircle size={15} />}
                onClick={() => setActionModal({ type: "REJECT", record: selected })}
              >
                Từ chối trả hàng
              </Button>
              <Button
                variant="primary"
                leftIcon={<CheckCircle2 size={15} />}
                onClick={() => setActionModal({ type: "APPROVE", record: selected })}
              >
                Duyệt trả hàng
              </Button>
            </div>
          ) : undefined
        }
      >
        {selected && (
          <>
            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Lý do khách hàng yêu cầu trả</span>
              <div className="ew-notice ew-notice--warning">{selected.reason}</div>
            </div>

            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">
                Dòng hàng trả ({selected.items.length})
              </span>
              {selected.items.map((it) => (
                <div key={it.returnItemId} className="ew-line-item">
                  <div>
                    <div className="ew-line-item__title">{it.productName}</div>
                    <div className="ew-line-item__meta ks-tabular">
                      <span>SKU: {it.sku}</span>
                      <span>·</span>
                      <span>SL trả: x{it.quantity}</span>
                      <span>·</span>
                      <span>{formatCurrency(it.unitPrice * it.quantity)}</span>
                    </div>
                  </div>
                  <StatusBadge status={it.inspectionResult} domain="inspection" />
                </div>
              ))}
            </div>

            {selected.rejectReason && (
              <div className="ew-notice ew-notice--danger">
                <div className="ew-notice__head">Lý do từ chối đã ghi nhận</div>
                <div>{selected.rejectReason}</div>
              </div>
            )}

            <div className="ew-notice ew-notice--info">
              Sau khi bạn duyệt (<code>Approved</code>), khách sẽ gửi hàng về Kho sàn để Quản lý kho kiểm định tình trạng trước khi Admin xử lý hoàn tiền.
            </div>
          </>
        )}
      </InspectionDrawer>

      <ReasonActionModal
        isOpen={Boolean(actionModal)}
        title={
          actionModal?.type === "APPROVE"
            ? "Duyệt yêu cầu trả hàng"
            : "Từ chối yêu cầu trả hàng"
        }
        description={
          actionModal
            ? `Phiếu ${actionModal.record.requestCode} (Đơn ${actionModal.record.orderCode} — Khách ${actionModal.record.customerName}).`
            : ""
        }
        confirmLabel={actionModal?.type === "APPROVE" ? "Xác nhận duyệt" : "Xác nhận từ chối"}
        tone={actionModal?.type === "APPROVE" ? "primary" : "danger"}
        requireReason={actionModal?.type === "REJECT"}
        reasonLabel="Lý do từ chối yêu cầu trả hàng (RejectReason)"
        onConfirm={handleConfirmModal}
        onClose={() => setActionModal(null)}
      />
    </section>
  );
};
