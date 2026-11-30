import React, { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { AlertTriangle, Boxes, RotateCcw, Warehouse } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useSellerShopsQuery } from "@/features/seller/hooks/useSellerCatalog";
import { aiService } from "@/services/ai.service";
import { warehouseService } from "@/services/warehouse.service";
import { STORAGE_TYPE_META } from "@/types/operations";
import type { StockoutRiskLevel } from "@/types/ai";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

const LOW_STOCK_THRESHOLD = 10;

const SELLER_FORECAST_BADGE: Record<StockoutRiskLevel, { label: string; bg: string; color: string }> = {
  OutOfStock: { label: "Hết hàng", bg: "#fee2e2", color: "#991b1b" },
  Critical: { label: "Nguy cấp", bg: "#fef2f2", color: "#b91c1c" },
  Warning: { label: "Sắp hết", bg: "#fef3c7", color: "#92400e" },
  Safe: { label: "An toàn", bg: "#dcfce7", color: "#166534" },
  NoDemand: { label: "Chưa có lực bán", bg: "#f1f5f9", color: "#475569" },
};

export const SellerInventoryPage: React.FC = () => {
  const shopsQuery = useSellerShopsQuery();

  const [query, setQuery] = useState("");
  const [shopFilter, setShopFilter] = useState("ALL");
  const [stockFilter, setStockFilter] = useState<"ALL" | "LOW" | "OUT" | "FORECAST_RISK">("ALL");

  const inventoryQuery = useQuery({
    queryKey: ["seller", "inventory", { search: query.trim() }],
    queryFn: () =>
      warehouseService.getInventory({
        search: query.trim() || undefined,
        page: 1,
        pageSize: 100,
      }),
  });

  const forecastQuery = useQuery({
    queryKey: ["seller", "ai-stockout-forecast"],
    queryFn: () => aiService.getSellerStockoutForecast(),
  });

  const myInventory = useMemo(
    () => inventoryQuery.data?.items ?? [],
    [inventoryQuery.data]
  );

  const forecastByVariant = useMemo(
    () => new Map((forecastQuery.data?.items ?? []).map((item) => [item.variantId, item])),
    [forecastQuery.data]
  );

  const shopOptions = useMemo(() => {
    const names = Array.from(
      new Set([
        ...(shopsQuery.data ?? []).map((s) => s.shopName),
        ...myInventory.map((i) => i.shopName),
      ])
    );
    return [
      { value: "ALL", label: "Tất cả gian hàng" },
      ...names.map((name) => ({ value: name, label: name })),
    ];
  }, [shopsQuery.data, myInventory]);

  const filtered = useMemo(() => {
    return myInventory.filter((row) => {
      if (shopFilter !== "ALL" && row.shopName !== shopFilter) return false;
      if (stockFilter === "OUT" && row.availableQuantity > 0) return false;
      if (
        stockFilter === "LOW" &&
        !(row.availableQuantity > 0 && row.availableQuantity <= LOW_STOCK_THRESHOLD)
      ) {
        return false;
      }
      if (stockFilter === "FORECAST_RISK") {
        const f = forecastByVariant.get(row.variantId);
        if (!f || (f.riskLevel !== "OutOfStock" && f.riskLevel !== "Critical" && f.riskLevel !== "Warning")) {
          return false;
        }
      }
      return true;
    });
  }, [myInventory, shopFilter, stockFilter, forecastByVariant]);

  const totals = useMemo(
    () => ({
      onHand: myInventory.reduce((sum, r) => sum + r.quantityOnHand, 0),
      reserved: myInventory.reduce((sum, r) => sum + r.quantityReserved, 0),
      available: myInventory.reduce((sum, r) => sum + r.availableQuantity, 0),
      lowOrOut: myInventory.filter((r) => r.availableQuantity <= LOW_STOCK_THRESHOLD).length,
    }),
    [myInventory]
  );

  const getStockStatus = (available: number) => {
    if (available <= 0) return "OutOfStock";
    if (available <= LOW_STOCK_THRESHOLD) return "LowStock";
    return "InStock";
  };

  return (
    <section>
      <PageHeader
        title="Tồn kho của tôi"
        subtitle="Theo dõi số lượng tồn thực tế, đang giữ chỗ và tồn khả dụng của từng biến thể trực tiếp từ MySQL kèm dự báo hết hàng 0-token."
      />

      <div className="ew-kpi-grid">
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Tổng tồn thực (OnHand)</span>
          <span className="ew-kpi-value ks-tabular">{totals.onHand} SP</span>
          <span className="ew-kpi-sub">{myInventory.length} vị trí lưu trữ tại Kho sàn</span>
        </div>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Đang giữ chỗ (Reserved)</span>
          <span className="ew-kpi-value ew-kpi-value--warning ks-tabular">{totals.reserved} SP</span>
          <span className="ew-kpi-sub">Giữ cho các đơn chờ xuất kho</span>
        </div>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Khả dụng bán (Available)</span>
          <span className="ew-kpi-value ew-kpi-value--primary ks-tabular">{totals.available} SP</span>
          <span className="ew-kpi-sub">Tính từ server (OnHand − Reserved)</span>
        </div>
        <div className="ew-kpi-card">
          <span className="ew-kpi-label">Biến thể cần chú ý</span>
          <span className="ew-kpi-value ew-kpi-value--danger ks-tabular">{totals.lowOrOut} SKU</span>
          <span className="ew-kpi-sub">Sắp hết hoặc đã hết hàng khả dụng</span>
        </div>
      </div>

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={query}
            onChange={setQuery}
            placeholder="Tìm theo SKU, tên sản phẩm hoặc mã vị trí kệ (VD: A-01-01)..."
            ariaLabel="Tìm kiếm tồn kho của tôi"
          />
        </div>
        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc theo shop"
            value={shopFilter}
            options={shopOptions}
            onChange={(e) => setShopFilter(e.target.value)}
          />
        </div>
        <div className="ew-toolbar__select">
          <Select
            aria-label="Lọc tình trạng tồn"
            value={stockFilter}
            options={[
              { value: "ALL", label: "Tất cả mức tồn" },
              { value: "FORECAST_RISK", label: "Dự báo hết ≤ 7 ngày" },
              { value: "LOW", label: "Sắp hết hàng" },
              { value: "OUT", label: "Hết hàng (0 khả dụng)" },
            ]}
            onChange={(e) =>
              setStockFilter(e.target.value as "ALL" | "LOW" | "OUT" | "FORECAST_RISK")
            }
          />
        </div>
        {(query || shopFilter !== "ALL" || stockFilter !== "ALL") && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              setQuery("");
              setShopFilter("ALL");
              setStockFilter("ALL");
            }}
          >
            Đặt lại
          </Button>
        )}
      </div>

      {inventoryQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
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
            description="Thử điều chỉnh bộ lọc gian hàng hoặc từ khóa tìm kiếm."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Biến thể (SKU / Sản phẩm)</th>
                  <th>Kho &amp; Vị trí kệ</th>
                  <th className="ew-table__cell--right">Tồn thực (OnHand)</th>
                  <th className="ew-table__cell--right">Giữ chỗ (Reserved)</th>
                  <th className="ew-table__cell--right">Khả dụng (Available)</th>
                  <th>Dự báo hết hàng</th>
                  <th className="ew-table__cell--right">Đề xuất gửi kho</th>
                  <th>Tình trạng</th>
                  <th>Cập nhật</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((row) => {
                  const status = getStockStatus(row.availableQuantity);
                  const forecast = forecastByVariant.get(row.variantId);
                  const forecastBadge = forecast ? SELLER_FORECAST_BADGE[forecast.riskLevel] : null;
                  const rowClass =
                    status === "OutOfStock"
                      ? "ew-row-highlight-danger"
                      : status === "LowStock"
                        ? "ew-row-highlight-warn"
                        : "";
                  return (
                    <tr key={row.inventoryId} className={rowClass}>
                      <td>
                        <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {row.productName}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SKU: <strong>{row.sku}</strong> · {row.variantName} · {row.shopName}
                        </div>
                      </td>
                      <td>
                        <div style={{ display: "inline-flex", alignItems: "center", gap: "6px", fontWeight: 700 }}>
                          <Warehouse size={14} color="var(--color-primary)" aria-hidden="true" />
                          <span className="ks-tabular">{row.locationCode}</span>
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
                            status === "OutOfStock"
                              ? "var(--color-danger)"
                              : status === "LowStock"
                                ? "var(--color-warning)"
                                : "var(--color-primary)",
                        }}
                      >
                        {row.availableQuantity}
                        {status !== "InStock" && (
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
                          "—"
                        )}
                      </td>
                      <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 700 }}>
                        {forecast && forecast.suggestedRestockQty > 0
                          ? `+${forecast.suggestedRestockQty}`
                          : "—"}
                      </td>
                      <td>
                        <StatusBadge status={status} domain="stock" />
                      </td>
                      <td className="ks-tabular" style={{ fontSize: "0.8rem", whiteSpace: "nowrap" }}>
                        {formatDate(row.updatedAt)}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </section>
  );
};
