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
import { operationsApiService } from "@/services/operationsApi.service";
import type { ReturnRequestApiDto } from "@/services/warehouse.service";
import type { ReturnStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

const TABS: Array<{ value: "ALL" | ReturnStatus; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Requested", label: "Chờ duyệt" },
  { value: "Approved", label: "Đã duyệt" },
  { value: "ItemsReceived", label: "Kho đã nhận" },
  { value: "Inspected", label: "Kho đã kiểm" },
  { value: "Completed", label: "Hoàn tất" },
  { value: "Rejected", label: "Từ chối" },
];

export const AdminReturnsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [statusFilter, setStatusFilter] = useState<"ALL" | ReturnStatus>("ALL");
  const [query, setQuery] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [modalAction, setModalAction] = useState<{
    type: "APPROVE" | "REJECT";
    record: ReturnRequestApiDto;
  } | null>(null);

  const returnsQuery = useQuery({
    queryKey: ["admin", "returns", { statusFilter, search: query.trim(), page, pageSize }],
    queryFn: () =>
      operationsApiService.getReturns({
        status: statusFilter !== "ALL" ? statusFilter : undefined,
        search: query.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const approveMutation = useMutation({
    mutationFn: (id: number) => operationsApiService.approveReturn(id),
    onSuccess: (updated) => {
      toast.success(`Admin đã duyệt yêu cầu trả hàng ${updated.requestCode}.`);
      setModalAction(null);
      queryClient.invalidateQueries({ queryKey: ["admin"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const rejectMutation = useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) =>
      operationsApiService.rejectReturn(id, reason),
    onSuccess: (updated) => {
      toast.success(`Admin đã từ chối yêu cầu trả hàng ${updated.requestCode}.`);
      setModalAction(null);
      queryClient.invalidateQueries({ queryKey: ["admin"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const returns = useMemo(
    () => returnsQuery.data?.items ?? [],
    [returnsQuery.data]
  );

  const filtered = useMemo(() => {
    if (statusFilter === "ALL") return returns;
    return returns.filter((r) => r.status === statusFilter);
  }, [returns, statusFilter]);

  const selected = returns.find((r) => r.returnRequestId === selectedId) ?? null;

  const handleConfirm = async (reason: string) => {
    if (!modalAction) return;
    if (modalAction.type === "APPROVE") {
      await approveMutation.mutateAsync(modalAction.record.returnRequestId);
    } else {
      await rejectMutation.mutateAsync({ id: modalAction.record.returnRequestId, reason });
    }
  };

  return (
    <section>
      <PageHeader
        title="Quản lý trả hàng toàn sàn"
        subtitle="Giám sát mọi yêu cầu trả hàng trên toàn sàn và can thiệp Duyệt / Từ chối thay Người bán khi cần."
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc trạng thái trả hàng toàn sàn">
        {TABS.map((tab) => {
          const active = statusFilter === tab.value;
          const count =
            tab.value === "ALL"
              ? returns.length
              : returns.filter((r) => r.status === tab.value).length;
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

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={query}
            onChange={setQuery}
            placeholder="Tìm mã RMA, mã đơn, tên khách hàng..."
            ariaLabel="Tìm kiếm yêu cầu trả hàng toàn sàn"
          />
        </div>
        {(statusFilter !== "ALL" || query !== "") && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              setStatusFilter("ALL");
              setQuery("");
            }}
          >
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
            title="Không có yêu cầu trả hàng phù hợp"
            description="Thử chuyển tab trạng thái khác."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã yêu cầu / Đơn hàng</th>
                  <th>Khách hàng</th>
                  <th>Lý do trả hàng</th>
                  <th>Ngày gửi</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Can thiệp</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((r) => (
                  <tr key={r.returnRequestId}>
                    <td>
                      <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                        {r.requestCode}
                      </div>
                      <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        {r.orderCode} (#SO-{r.sellerOrderId})
                      </div>
                    </td>
                    <td>
                      <div style={{ fontWeight: 600 }}>{r.customerName}</div>
                      <div style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        Seller #{r.sellerId}
                      </div>
                    </td>
                    <td style={{ maxWidth: "300px" }}>{r.reason}</td>
                    <td className="ks-tabular" style={{ fontSize: "0.82rem", whiteSpace: "nowrap" }}>
                      {formatDate(r.createdAt)}
                    </td>
                    <td>
                      <StatusBadge status={r.status} domain="return" />
                    </td>
                    <td className="ew-table__cell--right">
                      <Button
                        variant="secondary"
                        size="sm"
                        leftIcon={<Eye size={14} />}
                        onClick={() => setSelectedId(r.returnRequestId)}
                      >
                        Xem hồ sơ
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
        title={selected ? `Trả hàng ${selected.requestCode}` : ""}
        subtitle={selected ? `Đơn ${selected.orderCode} · Seller #${selected.sellerId}` : undefined}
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
                onClick={() => setModalAction({ type: "REJECT", record: selected })}
              >
                Từ chối thay Seller
              </Button>
              <Button
                variant="primary"
                leftIcon={<CheckCircle2 size={15} />}
                onClick={() => setModalAction({ type: "APPROVE", record: selected })}
              >
                Duyệt thay Seller
              </Button>
            </div>
          ) : undefined
        }
      >
        {selected && (
          <>
            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Phản ánh từ khách hàng ({selected.customerName})</span>
              <div className="ew-notice ew-notice--warning">{selected.reason}</div>
            </div>

            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Dòng hàng trả &amp; Kết quả kiểm kho</span>
              {selected.items.map((it) => (
                <div key={it.returnItemId} className="ew-line-item">
                  <div>
                    <div className="ew-line-item__title">{it.productName}</div>
                    <div className="ew-line-item__meta ks-tabular">
                      <span>SKU: {it.sku} · x{it.quantity}</span>
                      <span>·</span>
                      <span>{formatCurrency(it.unitPrice * it.quantity)}</span>
                      {it.restockLocationCode && (
                        <>
                          <span>·</span>
                          <span>Kệ đích: {it.restockLocationCode}</span>
                        </>
                      )}
                    </div>
                  </div>
                  <StatusBadge status={it.inspectionResult} domain="inspection" />
                </div>
              ))}
            </div>

            {selected.rejectReason && (
              <div className="ew-notice ew-notice--danger">
                <div className="ew-notice__head">Lý do từ chối</div>
                <div>{selected.rejectReason}</div>
              </div>
            )}
          </>
        )}
      </InspectionDrawer>

      <ReasonActionModal
        isOpen={Boolean(modalAction)}
        title={
          modalAction?.type === "APPROVE"
            ? "Admin duyệt yêu cầu trả hàng thay Seller"
            : "Admin từ chối yêu cầu trả hàng"
        }
        description={
          modalAction
            ? `Phiếu ${modalAction.record.requestCode} — Đơn ${modalAction.record.orderCode}.`
            : ""
        }
        confirmLabel={modalAction?.type === "APPROVE" ? "Xác nhận duyệt" : "Xác nhận từ chối"}
        tone={modalAction?.type === "APPROVE" ? "primary" : "danger"}
        requireReason={modalAction?.type === "REJECT"}
        reasonLabel="Lý do Admin từ chối (RejectReason)"
        onConfirm={handleConfirm}
        onClose={() => setModalAction(null)}
      />
    </section>
  );
};
