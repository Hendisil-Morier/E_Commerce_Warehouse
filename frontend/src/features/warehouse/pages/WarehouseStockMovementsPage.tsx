import React, { useMemo, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { FileText, Lock, RotateCcw } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Input } from "@/components/ui/Input";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { warehouseService, type StockMovementApiDto } from "@/services/warehouse.service";
import type { StockMovementType } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

const MOVEMENT_OPTIONS: Array<{ value: "ALL" | StockMovementType; label: string }> = [
  { value: "ALL", label: "Tất cả 9 loại biến động" },
  { value: "Receipt", label: "Nhập kho (Receipt)" },
  { value: "Issue", label: "Xuất kho (Issue)" },
  { value: "Reserve", label: "Giữ chỗ đơn (Reserve)" },
  { value: "ReleaseReserve", label: "Nhả giữ chỗ (ReleaseReserve)" },
  { value: "ReturnIn", label: "Nhập hàng hoàn (ReturnIn)" },
  { value: "Adjustment", label: "Điều chỉnh tồn (Adjustment)" },
  { value: "TransferIn", label: "Nhận điều chuyển (TransferIn)" },
  { value: "TransferOut", label: "Xuất điều chuyển (TransferOut)" },
  { value: "StockCount", label: "Kiểm kê kho (StockCount)" },
];

function formatDelta(val: number): string {
  if (val > 0) return `+${val}`;
  return String(val);
}

function getReferenceLink(m: StockMovementApiDto): string | null {
  if (m.referenceType === "Receipt") return `/warehouse/receipts/${m.referenceId}`;
  if (m.referenceType === "Issue") return `/warehouse/issues/${m.referenceId}`;
  if (m.referenceType === "ReturnRequest") return `/warehouse/returns`;
  return null;
}

export const WarehouseStockMovementsPage: React.FC = () => {
  const [searchParams] = useSearchParams();
  const variantIdParam = searchParams.get("variantId");
  const variantId = variantIdParam ? Number(variantIdParam) : undefined;

  const [query, setQuery] = useState(searchParams.get("sku") ?? "");
  const [movementType, setMovementType] = useState<"ALL" | StockMovementType>("ALL");
  const [fromDate, setFromDate] = useState("");
  const [toDate, setToDate] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const movementsQuery = useQuery({
    queryKey: [
      "warehouse",
      "stock-movements",
      { variantId, movementType, fromDate, toDate, page, pageSize },
    ],
    queryFn: () =>
      warehouseService.getStockMovements({
        variantId: variantId && variantId > 0 ? variantId : undefined,
        movementType: movementType !== "ALL" ? movementType : undefined,
        from: fromDate ? `${fromDate}T00:00:00Z` : undefined,
        to: toDate ? `${toDate}T23:59:59Z` : undefined,
        page,
        pageSize,
      }),
  });

  const movements = useMemo(
    () => movementsQuery.data?.items ?? [],
    [movementsQuery.data]
  );

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return movements;
    return movements.filter((m) => {
      const refCode = `${m.referenceType}#${m.referenceId}`.toLowerCase();
      return (
        m.sku.toLowerCase().includes(q) ||
        m.productName.toLowerCase().includes(q) ||
        m.locationCode.toLowerCase().includes(q) ||
        refCode.includes(q) ||
        (m.createdByName?.toLowerCase().includes(q) ?? false) ||
        (m.note?.toLowerCase().includes(q) ?? false)
      );
    });
  }, [movements, query]);

  return (
    <section>
      <PageHeader
        title="Thẻ kho (Sổ cái biến động tồn)"
        subtitle="Sổ cái biến động tồn kho chỉ ghi thêm (bất biến): tách rõ biến động tồn thực và giữ chỗ cùng chứng từ gốc & người thực hiện."
        badge={
          <span className="ew-chip">
            <Lock size={12} aria-hidden="true" />
            <span>Bất biến · Không sửa/xóa</span>
          </span>
        }
      />

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px", flexWrap: "wrap" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={query}
            onChange={setQuery}
            placeholder="Tìm theo SKU, vị trí kệ, chứng từ hoặc người thực hiện..."
            ariaLabel="Tìm kiếm thẻ kho"
          />
        </div>

        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc loại biến động"
            value={movementType}
            options={MOVEMENT_OPTIONS}
            onChange={(e) => setMovementType(e.target.value as "ALL" | StockMovementType)}
          />
        </div>

        <div className="ew-date-range">
          <Input
            type="date"
            aria-label="Từ ngày"
            value={fromDate}
            onChange={(e) => setFromDate(e.target.value)}
            style={{ width: "155px" }}
          />
          <span style={{ color: "var(--color-muted)", fontSize: "0.85rem" }}>→</span>
          <Input
            type="date"
            aria-label="Đến ngày"
            value={toDate}
            onChange={(e) => setToDate(e.target.value)}
            style={{ width: "155px" }}
          />
        </div>

        {(query || movementType !== "ALL" || fromDate || toDate) && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              setQuery("");
              setMovementType("ALL");
              setFromDate("");
              setToDate("");
            }}
          >
            Đặt lại
          </Button>
        )}
      </div>

      {movementsQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={6} height={22} />
          </div>
        </div>
      ) : movementsQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(movementsQuery.error)}
            onRetry={() => movementsQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<FileText size={28} />}
            title="Chưa có bút toán thẻ kho phù hợp"
            description="Xác nhận phiếu nhập, xuất kho hoặc kiểm hàng trả để hệ thống tự động ghi sổ cái."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Thời gian</th>
                  <th>SKU / Vị trí kệ</th>
                  <th>Loại biến động</th>
                  <th className="ew-table__cell--right">Δ Tồn thực (OnHand)</th>
                  <th className="ew-table__cell--right">Δ Giữ chỗ (Reserved)</th>
                  <th className="ew-table__cell--right">Tồn sau (OnHand / Res)</th>
                  <th>Chứng từ gốc</th>
                  <th>Người thực hiện</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((m) => {
                  const refLink = getReferenceLink(m);
                  const refLabel = `${m.referenceType} #${m.referenceId}`;
                  const onHandColor =
                    m.onHandChange > 0
                      ? "var(--color-primary)"
                      : m.onHandChange < 0
                        ? "var(--color-danger)"
                        : "var(--color-muted)";
                  const resColor =
                    m.reservedChange > 0
                      ? "var(--color-warning)"
                      : m.reservedChange < 0
                        ? "var(--color-info)"
                        : "var(--color-muted)";
                  return (
                    <tr key={m.stockMovementId}>
                      <td className="ks-tabular" style={{ whiteSpace: "nowrap", fontSize: "0.82rem" }}>
                        {formatDate(m.createdAt)}
                      </td>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {m.sku} · {m.locationCode}
                        </div>
                        <div style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {m.productName}
                        </div>
                      </td>
                      <td>
                        <StatusBadge status={m.movementType} />
                      </td>
                      <td
                        className="ew-table__cell--right ks-tabular"
                        style={{ fontWeight: 800, color: onHandColor }}
                      >
                        {formatDelta(m.onHandChange)}
                      </td>
                      <td
                        className="ew-table__cell--right ks-tabular"
                        style={{ fontWeight: 700, color: resColor }}
                      >
                        {formatDelta(m.reservedChange)}
                      </td>
                      <td className="ew-table__cell--right ks-tabular">
                        <strong>{m.onHandAfter}</strong>{" "}
                        <span style={{ color: "var(--color-muted)" }}>/ {m.reservedAfter}</span>
                      </td>
                      <td className="ks-tabular">
                        {refLink ? (
                          <Link
                            to={refLink}
                            style={{ fontWeight: 700, color: "var(--color-primary)", textDecoration: "underline" }}
                          >
                            {refLabel}
                          </Link>
                        ) : (
                          <span style={{ fontWeight: 600 }}>{refLabel}</span>
                        )}
                        <div style={{ fontSize: "0.74rem", color: "var(--color-muted)" }}>
                          {m.referenceType}
                        </div>
                      </td>
                      <td>
                        <div style={{ fontSize: "0.84rem", fontWeight: 600 }}>
                          {m.createdByName ?? "Hệ thống"}
                        </div>
                        {m.note && (
                          <div style={{ fontSize: "0.75rem", color: "var(--color-muted)", maxWidth: "240px" }}>
                            {m.note}
                          </div>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {movementsQuery.data && movementsQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={movementsQuery.data.page}
                pageSize={movementsQuery.data.pageSize}
                totalItems={movementsQuery.data.totalItems}
                totalPages={movementsQuery.data.totalPages}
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
