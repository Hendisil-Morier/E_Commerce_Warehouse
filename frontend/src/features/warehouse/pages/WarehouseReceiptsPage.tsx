import React, { useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { ArrowDownToLine, Eye, Plus, RotateCcw, ShieldAlert } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useUrlFilters } from "@/hooks/useUrlFilters";
import { warehouseService } from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { RECEIPT_TYPE_LABELS, type ReceiptStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

const RECEIPT_TABS: Array<{ value: "ALL" | ReceiptStatus; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Draft", label: "Nháp (Chờ xác nhận)" },
  { value: "Confirmed", label: "Đã xác nhận nhập" },
  { value: "Cancelled", label: "Đã hủy" },
];

export const WarehouseReceiptsPage: React.FC = () => {
  const navigate = useNavigate();
  const currentUser = useAuthStore((s) => s.user);
  const { filters, setFilter, resetFilters } = useUrlFilters({
    defaults: { status: "ALL", q: "" },
  });

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const receiptsQuery = useQuery({
    queryKey: ["warehouse", "receipts", { status: filters.status, search: filters.q.trim(), page, pageSize }],
    queryFn: () =>
      warehouseService.getReceipts({
        status: filters.status !== "ALL" ? filters.status : undefined,
        search: filters.q.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const receipts = useMemo(
    () => receiptsQuery.data?.items ?? [],
    [receiptsQuery.data]
  );

  const filtered = useMemo(() => {
    if (filters.status === "ALL") return receipts;
    return receipts.filter((r) => r.status === filters.status);
  }, [receipts, filters.status]);

  return (
    <section>
      <PageHeader
        title="Danh sách phiếu nhập kho"
        subtitle="Quản lý phiếu nhập hàng từ Người bán vào Kho sàn theo luồng Draft → Confirmed (tách quyền người tạo ≠ người xác nhận)."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={16} />}
            onClick={() => navigate(ROUTES.WAREHOUSE_RECEIPT_NEW)}
          >
            Tạo phiếu nhập
          </Button>
        }
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc trạng thái phiếu nhập">
        {RECEIPT_TABS.map((tab) => {
          const active = filters.status === tab.value;
          const count =
            tab.value === "ALL"
              ? receipts.length
              : receipts.filter((r) => r.status === tab.value).length;
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={active}
              className={`ew-tab-btn ${active ? "ew-tab-btn--active" : ""}`}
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
            onChange={(v) => setFilter("q", v)}
            placeholder="Tìm theo mã phiếu nhập hoặc ghi chú..."
            ariaLabel="Tìm kiếm phiếu nhập kho"
          />
        </div>
        {(filters.status !== "ALL" || filters.q !== "") && (
          <Button variant="secondary" size="sm" leftIcon={<RotateCcw size={14} />} onClick={resetFilters}>
            Đặt lại
          </Button>
        )}
      </div>

      {receiptsQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : receiptsQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(receiptsQuery.error)}
            onRetry={() => receiptsQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<ArrowDownToLine size={28} />}
            title="Chưa có phiếu nhập kho phù hợp"
            description="Tạo phiếu nhập Draft mới để tiếp nhận hàng hóa vào Kho sàn."
            action={
              <Button variant="primary" onClick={() => navigate(ROUTES.WAREHOUSE_RECEIPT_NEW)}>
                Tạo phiếu nhập mới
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
                  <th>Mã phiếu / Loại nhập</th>
                  <th>Kho &amp; Nguồn (Seller)</th>
                  <th className="ew-table__cell--center">Số dòng / Tổng SL</th>
                  <th>Người tạo / Ngày tạo</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Chi tiết</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((rec) => {
                  const isOwnDraft =
                    rec.status === "Draft" &&
                    currentUser !== null &&
                    rec.createdBy === currentUser.userId;

                  return (
                    <tr key={rec.receiptId}>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {rec.receiptCode}
                        </div>
                        <div style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {RECEIPT_TYPE_LABELS[rec.receiptType] ?? rec.receiptType}
                        </div>
                      </td>
                      <td>
                        <div style={{ fontWeight: 600 }}>{rec.warehouseName}</div>
                        <div style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          {rec.senderSellerName ?? "—"}
                        </div>
                      </td>
                      <td className="ew-table__cell--center ks-tabular">
                        {rec.totalLines} dòng · <strong>{rec.totalQuantity} SP</strong>
                      </td>
                      <td>
                        <div style={{ fontSize: "0.85rem", fontWeight: 600 }}>
                          {rec.createdByName ?? `User #${rec.createdBy}`}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {formatDate(rec.createdAt)}
                        </div>
                        {isOwnDraft && (
                          <div style={{ fontSize: "0.72rem", color: "var(--color-warning)", display: "inline-flex", alignItems: "center", gap: "4px", marginTop: "2px" }}>
                            <ShieldAlert size={12} aria-hidden="true" />
                            <span>Phiếu bạn tạo (cần WM khác duyệt)</span>
                          </div>
                        )}
                      </td>
                      <td>
                        <StatusBadge status={rec.status} domain="receipt" />
                      </td>
                      <td className="ew-table__cell--right">
                        <Button
                          variant="secondary"
                          size="sm"
                          leftIcon={<Eye size={14} />}
                          onClick={() => navigate(`/warehouse/receipts/${rec.receiptId}`)}
                        >
                          Mở phiếu
                        </Button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {receiptsQuery.data && receiptsQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={receiptsQuery.data.page}
                pageSize={receiptsQuery.data.pageSize}
                totalItems={receiptsQuery.data.totalItems}
                totalPages={receiptsQuery.data.totalPages}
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
