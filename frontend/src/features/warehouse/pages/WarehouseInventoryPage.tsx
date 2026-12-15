import React, { useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { AlertTriangle, Boxes, Eye, History, RotateCcw } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { InspectionDrawer } from "@/components/common/InspectionDrawer";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { aiService } from "@/services/ai.service";
import { warehouseService } from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { STORAGE_TYPE_META, type StorageType } from "@/types/operations";
import type { StockoutRiskLevel } from "@/types/ai";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

const LOW_STOCK_THRESHOLD = 10;

const FORECAST_BADGE: Record<StockoutRiskLevel, { label: string; bg: string; color: string }> = {
  OutOfStock: { label: "Hết hàng", bg: "#fee2e2", color: "#991b1b" },
  Critical: { label: "Nguy cấp", bg: "#fef2f2", color: "#b91c1c" },
  Warning: { label: "Sắp hết", bg: "#fef3c7", color: "#92400e" },
  Safe: { label: "An toàn", bg: "#dcfce7", color: "#166534" },
  NoDemand: { label: "Chưa phát sinh bán", bg: "#f1f5f9", color: "#475569" },
};

export const WarehouseInventoryPage: React.FC = () => {
  const navigate = useNavigate();
  const currentUser = useAuthStore((s) => s.user);
  const isWarehouseManager = hasRole(currentUser, ROLES.WAREHOUSE_MANAGER);

  const [warehouseFilter, setWarehouseFilter] = useState("ALL");
  const [zoneFilter, setZoneFilter] = useState<"ALL" | StorageType>("ALL");
  const [riskFilter, setRiskFilter] = useState<"ALL" | "AT_RISK">("ALL");
  const [query, setQuery] = useState("");
  const [selectedId, setSelectedId] = useState<number | null>(null);

  const parsedWhId = warehouseFilter !== "ALL" ? Number(warehouseFilter) : undefined;

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "list"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 100 }),
  });

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const inventoryQuery = useQuery({
    queryKey: ["warehouse", "inventory", { warehouseId: parsedWhId, search: query.trim(), page, pageSize }],
    queryFn: () =>
      warehouseService.getInventory({
        warehouseId: parsedWhId,
        search: query.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const forecastQuery = useQuery({
    queryKey: ["warehouse", "ai-stockout-forecast", { warehouseId: parsedWhId }],
    queryFn: () => aiService.getWarehouseStockoutForecast({ warehouseId: parsedWhId }),
    enabled: isWarehouseManager,
  });

  const warehouses = warehousesQuery.data?.items ?? [];
  const inventory = useMemo(
    () => inventoryQuery.data?.items ?? [],
    [inventoryQuery.data]
  );
  const forecastSummary = useMemo(
    () =>
      forecastQuery.data ?? {
        outOfStockCount: 0,
        criticalCount: 0,
        warningCount: 0,
        safeCount: 0,
        noDemandCount: 0,
        items: [],
      },
    [forecastQuery.data]
  );

  const forecastByVariant = useMemo(
    () => new Map(forecastSummary.items.map((item) => [item.variantId, item])),
    [forecastSummary]
  );

  const filtered = useMemo(() => {
    return inventory.filter((row) => {
      if (zoneFilter !== "ALL" && row.storageType !== zoneFilter) return false;
      if (riskFilter === "AT_RISK") {
        const f = forecastByVariant.get(row.variantId);
        if (!f || (f.riskLevel !== "OutOfStock" && f.riskLevel !== "Critical" && f.riskLevel !== "Warning")) {
          return false;
        }
      }
      return true;
    });
  }, [inventory, zoneFilter, riskFilter, forecastByVariant]);

  const selected = inventory.find((r) => r.inventoryId === selectedId) ?? null;

  const getStockBadge = (available: number) => {
    if (available <= 0) return "OutOfStock";
    if (available <= LOW_STOCK_THRESHOLD) return "LowStock";
    return "InStock";
  };

  return (
    <section>
      <PageHeader
        title="Tồn kho theo vị trí"
        subtitle="Tra cứu số lượng tồn thực, đang giữ chỗ và tồn khả dụng theo từng vị trí kệ & biến thể kèm dự báo hết hàng."
        actions={
          <Button
            variant="secondary"
            leftIcon={<History size={16} />}
            onClick={() => navigate(ROUTES.WAREHOUSE_STOCK_MOVEMENTS)}
          >
            Mở Thẻ kho
          </Button>
        }
      />

      {/* Stockout Forecast KPI Summary (Real Backend 0-Token API) */}
      <div className="ew-kpi-grid" style={{ marginBottom: "16px" }}>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Hết hàng (0 khả dụng)</span>
          <span className="ew-kpi-value ew-kpi-value--danger ks-tabular">
            {forecastQuery.isLoading ? "…" : `${forecastSummary.outOfStockCount} SKU`}
          </span>
          <span className="ew-kpi-sub">Cần nhập bổ sung ngay</span>
        </div>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Nguy cấp (≤ 3 ngày)</span>
          <span className="ew-kpi-value ew-kpi-value--danger ks-tabular">
            {forecastQuery.isLoading ? "…" : `${forecastSummary.criticalCount} SKU`}
          </span>
          <span className="ew-kpi-sub">Dự báo hết trước thời gian nhập</span>
        </div>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Cần chú ý (4 – 7 ngày)</span>
          <span className="ew-kpi-value ew-kpi-value--warning ks-tabular">
            {forecastQuery.isLoading ? "…" : `${forecastSummary.warningCount} SKU`}
          </span>
          <span className="ew-kpi-sub">Nên lên kế hoạch nhập trong tuần</span>
        </div>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">An toàn (&gt; 7 ngày)</span>
          <span className="ew-kpi-value ew-kpi-value--primary ks-tabular">
            {forecastQuery.isLoading ? "…" : `${forecastSummary.safeCount} SKU`}
          </span>
          <span className="ew-kpi-sub">Dự báo theo tốc độ bán 7 ngày / 30 ngày</span>
        </div>
      </div>

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={query}
            onChange={setQuery}
            placeholder="Tìm theo SKU, tên sản phẩm, vị trí kệ (A-01-01) hoặc tên shop..."
            ariaLabel="Tìm kiếm tồn kho theo vị trí"
          />
        </div>
        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc kho"
            value={warehouseFilter}
            options={[
              { value: "ALL", label: "Tất cả kho" },
              ...warehouses.map((w) => ({ value: String(w.warehouseId), label: w.warehouseName })),
            ]}
            onChange={(e) => setWarehouseFilter(e.target.value)}
          />
        </div>
        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc phân khu"
            value={zoneFilter}
            options={[
              { value: "ALL", label: "Tất cả phân khu" },
              { value: "Standard", label: "Kệ tiêu chuẩn" },
              { value: "Cold", label: "Kho lạnh" },
              { value: "Fragile", label: "Hàng dễ vỡ" },
              { value: "Hazardous", label: "Hàng đặc thù" },
              { value: "Damaged", label: "Khu hàng hỏng" },
            ]}
            onChange={(e) => setZoneFilter(e.target.value as "ALL" | StorageType)}
          />
        </div>
        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc dự báo hết hàng"
            value={riskFilter}
            options={[
              { value: "ALL", label: "Tất cả dự báo" },
              { value: "AT_RISK", label: "Sắp hết / Hết hàng (≤ 7 ngày)" },
            ]}
            onChange={(e) => setRiskFilter(e.target.value as "ALL" | "AT_RISK")}
          />
        </div>
        {(query || warehouseFilter !== "ALL" || zoneFilter !== "ALL" || riskFilter !== "ALL") && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              setQuery("");
              setWarehouseFilter("ALL");
              setZoneFilter("ALL");
              setRiskFilter("ALL");
            }}
          >
            Đặt lại
          </Button>
        )}
      </div>

      {inventoryQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={6} height={22} />
          </div>
        </div>
      ) : inventoryQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(inventoryQuery.error)}
            onRetry={() => inventoryQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<Boxes size={28} />}
            title="Không có bản ghi tồn kho phù hợp"
            description="Thử chọn kho/phân khu khác hoặc kiểm tra phiếu nhập kho."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Biến thể (SKU / Sản phẩm)</th>
                  <th>Shop / Seller</th>
                  <th>Kho &amp; Vị trí kệ</th>
                  <th className="ew-table__cell--right">OnHand</th>
                  <th className="ew-table__cell--right">Reserved</th>
                  <th className="ew-table__cell--right">Available</th>
                  <th>Dự báo hết hàng (0-token)</th>
                  <th className="ew-table__cell--right">Đề xuất nhập</th>
                  <th>Tình trạng</th>
                  <th className="ew-table__cell--right">Chi tiết</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((row) => {
                  const stockState = getStockBadge(row.availableQuantity);
                  const forecast = forecastByVariant.get(row.variantId);
                  const forecastBadge = forecast ? FORECAST_BADGE[forecast.riskLevel] : null;
                  const rowClass =
                    stockState === "OutOfStock"
                      ? "ew-row-highlight-danger"
                      : stockState === "LowStock"
                        ? "ew-row-highlight-warn"
                        : "";
                  return (
                    <tr key={row.inventoryId} className={rowClass}>
                      <td>
                        <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {row.productName}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SKU: <strong>{row.sku}</strong> · {row.variantName}
                        </div>
                      </td>
                      <td style={{ fontSize: "0.86rem" }}>{row.shopName}</td>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 800, color: "var(--color-dark)" }}>
                          {row.locationCode}
                        </div>
                        <div style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {row.warehouseName} · {(STORAGE_TYPE_META[row.storageType] ?? STORAGE_TYPE_META.Standard).shortLabel}
                        </div>
                      </td>
                      <td className="ew-table__cell--right ks-tabular">{row.quantityOnHand}</td>
                      <td className="ew-table__cell--right ks-tabular">{row.quantityReserved}</td>
                      <td
                        className="ew-table__cell--right ks-tabular"
                        style={{
                          fontWeight: 800,
                          color:
                            stockState === "OutOfStock"
                              ? "var(--color-danger)"
                              : stockState === "LowStock"
                                ? "var(--color-warning)"
                                : "var(--color-primary)",
                        }}
                      >
                        {row.availableQuantity}
                        {stockState !== "InStock" && (
                          <AlertTriangle
                            size={13}
                            style={{ display: "inline", marginLeft: "4px", verticalAlign: "-2px" }}
                            aria-hidden="true"
                          />
                        )}
                      </td>
                      <td>
                        {forecast && forecastBadge ? (
                          <div style={{ display: "flex", flexDirection: "column", gap: "3px" }}>
                            <span
                              style={{
                                display: "inline-block",
                                width: "fit-content",
                                padding: "2px 8px",
                                borderRadius: "999px",
                                fontSize: "0.75rem",
                                fontWeight: 700,
                                background: forecastBadge.bg,
                                color: forecastBadge.color,
                              }}
                            >
                              {forecast.daysOfSupply !== null
                                ? `${forecastBadge.label} (~${forecast.daysOfSupply} ngày)`
                                : forecastBadge.label}
                            </span>
                            <span className="ks-tabular" style={{ fontSize: "0.75rem", color: "var(--color-muted)" }}>
                              Bán TB: {forecast.dailyVelocity}/ngày
                            </span>
                          </div>
                        ) : (
                          <span style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>—</span>
                        )}
                      </td>
                      <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 700 }}>
                        {forecast && forecast.suggestedRestockQty > 0
                          ? `+${forecast.suggestedRestockQty}`
                          : "—"}
                      </td>
                      <td>
                        <StatusBadge status={stockState} domain="stock" />
                      </td>
                      <td className="ew-table__cell--right">
                        <Button
                          variant="secondary"
                          size="sm"
                          leftIcon={<Eye size={14} />}
                          onClick={() => setSelectedId(row.inventoryId)}
                        >
                          Xem
                        </Button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {inventoryQuery.data && inventoryQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={inventoryQuery.data.page}
                pageSize={inventoryQuery.data.pageSize}
                totalItems={inventoryQuery.data.totalItems}
                totalPages={inventoryQuery.data.totalPages}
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
        title={selected ? `Tồn kho · ${selected.sku}` : ""}
        subtitle={selected ? `${selected.warehouseName} · Kệ ${selected.locationCode}` : undefined}
        headerBadge={
          selected ? (
            <StatusBadge status={getStockBadge(selected.availableQuantity)} domain="stock" />
          ) : undefined
        }
        onClose={() => setSelectedId(null)}
        footer={
          selected && isWarehouseManager ? (
            <Button
              variant="primary"
              fullWidth
              leftIcon={<History size={15} />}
              onClick={() =>
                navigate(`${ROUTES.WAREHOUSE_STOCK_MOVEMENTS}?variantId=${selected.variantId}&sku=${encodeURIComponent(selected.sku)}`)
              }
            >
              Xem Thẻ kho biến động cho SKU {selected.sku}
            </Button>
          ) : undefined
        }
      >
        {selected && (
          <>
            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Số lượng chuẩn CSDL (Inventory)</span>
              <div className="ew-stat-pair ew-stat-pair--3 ks-tabular">
                <div className="ew-stat-tile">
                  <div className="ew-stat-tile__value">{selected.quantityOnHand}</div>
                  <div className="ew-stat-tile__label">Tồn thực (OnHand)</div>
                </div>
                <div className="ew-stat-tile">
                  <div className="ew-stat-tile__value" style={{ color: "var(--color-warning)" }}>
                    {selected.quantityReserved}
                  </div>
                  <div className="ew-stat-tile__label">Giữ chỗ (Reserved)</div>
                </div>
                <div className="ew-stat-tile">
                  <div className="ew-stat-tile__value" style={{ color: "var(--color-primary)" }}>
                    {selected.availableQuantity}
                  </div>
                  <div className="ew-stat-tile__label">Khả dụng (Available)</div>
                </div>
              </div>
            </div>

            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Thông tin định danh vị trí</span>
              <div className="ew-info-list">
                <div className="ew-info-row">
                  <span className="ew-info-key">Sản phẩm</span>
                  <span className="ew-info-val">{selected.productName}</span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Biến thể</span>
                  <span className="ew-info-val">{selected.variantName}</span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Gian hàng sở hữu</span>
                  <span className="ew-info-val">{selected.shopName}</span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Phân khu lưu trữ</span>
                  <span className="ew-info-val">
                    {(STORAGE_TYPE_META[selected.storageType] ?? STORAGE_TYPE_META.Standard).label}
                  </span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Cập nhật gần nhất</span>
                  <span className="ew-info-val ks-tabular">{formatDate(selected.updatedAt)}</span>
                </div>
              </div>
            </div>
          </>
        )}
      </InspectionDrawer>
    </section>
  );
};
