import React, { useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { ArrowUpFromLine, Barcode, Eye, PackageCheck, RotateCcw } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useUrlFilters } from "@/hooks/useUrlFilters";
import { warehouseService } from "@/services/warehouse.service";
import { ISSUE_TYPE_LABELS, type IssueStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

const ISSUE_TABS: Array<{ value: "ALL" | IssueStatus; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Draft", label: "Nháp (Chờ duyệt)" },
  { value: "Approved", label: "Đã duyệt" },
  { value: "Picking", label: "Đang soạn" },
  { value: "Packed", label: "Đã đóng gói" },
  { value: "Dispatched", label: "Đã xuất kho" },
  { value: "Cancelled", label: "Đã hủy" },
];

export const WarehouseIssuesPage: React.FC = () => {
  const navigate = useNavigate();
  const { filters, setFilter, resetFilters } = useUrlFilters({
    defaults: { status: "ALL", q: "" },
  });

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const issuesQuery = useQuery({
    queryKey: ["warehouse", "issues", { status: filters.status, search: filters.q.trim(), page, pageSize }],
    queryFn: () =>
      warehouseService.getIssues({
        status: filters.status !== "ALL" ? filters.status : undefined,
        search: filters.q.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const issues = useMemo(
    () => issuesQuery.data?.items ?? [],
    [issuesQuery.data]
  );

  const filtered = useMemo(() => {
    if (filters.status === "ALL") return issues;
    return issues.filter((iss) => iss.status === filters.status);
  }, [issues, filters.status]);

  return (
    <section>
      <PageHeader
        title="Danh sách phiếu xuất kho"
        subtitle="Điều phối quy trình xuất kho: Draft → Approved → Picking → Packed → Dispatched (trừ tồn)."
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc trạng thái phiếu xuất">
        {ISSUE_TABS.map((tab) => {
          const active = filters.status === tab.value;
          const count =
            tab.value === "ALL"
              ? issues.length
              : issues.filter((i) => i.status === tab.value).length;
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
            placeholder="Tìm mã phiếu xuất (ISS-...), mã đơn tổng hoặc ghi chú..."
            ariaLabel="Tìm kiếm phiếu xuất kho"
          />
        </div>
        {(filters.status !== "ALL" || filters.q !== "") && (
          <Button variant="secondary" size="sm" leftIcon={<RotateCcw size={14} />} onClick={resetFilters}>
            Đặt lại
          </Button>
        )}
      </div>

      {issuesQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : issuesQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(issuesQuery.error)}
            onRetry={() => issuesQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<ArrowUpFromLine size={28} />}
            title="Chưa có phiếu xuất kho phù hợp"
            description="Khi Seller xác nhận đơn con, phiếu xuất OrderFulfillment sẽ tự động xuất hiện tại đây."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã phiếu xuất / Ngày tạo</th>
                  <th>Đơn hàng gốc &amp; Kho</th>
                  <th>Loại xuất (IssueType)</th>
                  <th className="ew-table__cell--center">Tiến độ lấy hàng</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Trạm thao tác</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((iss) => {
                  const allPicked = iss.totalQuantity > 0 && iss.totalPickedQuantity >= iss.totalQuantity;
                  return (
                    <tr key={iss.issueId}>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {iss.issueCode}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {formatDate(iss.createdAt)}
                        </div>
                      </td>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 600 }}>
                          {iss.orderCode ?? (iss.sellerOrderId ? `SellerOrder #${iss.sellerOrderId}` : "Xuất nội bộ")}
                        </div>
                        <div style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          {iss.warehouseName}
                        </div>
                      </td>
                      <td>{ISSUE_TYPE_LABELS[iss.issueType] ?? iss.issueType}</td>
                      <td className="ew-table__cell--center ks-tabular">
                        <strong>{iss.totalPickedQuantity}</strong> / {iss.totalQuantity} SP ({iss.details.length} dòng)
                      </td>
                      <td>
                        <StatusBadge status={iss.status} domain="issue" />
                      </td>
                      <td className="ew-table__cell--right">
                        <div style={{ display: "inline-flex", gap: "6px" }}>
                          {iss.status === "Picking" && (
                            <Button
                              variant="secondary"
                              size="sm"
                              leftIcon={<Barcode size={14} />}
                              onClick={() => navigate(`/warehouse/issues/${iss.issueId}/pick`)}
                            >
                              Soạn hàng
                            </Button>
                          )}
                          {iss.status === "Picking" && allPicked && (
                            <Button
                              variant="primary"
                              size="sm"
                              leftIcon={<PackageCheck size={14} />}
                              onClick={() => navigate(`/warehouse/issues/${iss.issueId}/pack`)}
                            >
                              Đóng gói
                            </Button>
                          )}
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Eye size={14} />}
                            onClick={() => navigate(`/warehouse/issues/${iss.issueId}`)}
                          >
                            Chi tiết
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {issuesQuery.data && issuesQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={issuesQuery.data.page}
                pageSize={issuesQuery.data.pageSize}
                totalItems={issuesQuery.data.totalItems}
                totalPages={issuesQuery.data.totalPages}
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
