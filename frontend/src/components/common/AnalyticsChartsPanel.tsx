import React, { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  Area,
  AreaChart,
  Bar,
  BarChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import { Download, TrendingUp } from "lucide-react";
import { ErrorState } from "@/components/common/ErrorState";
import { Button } from "@/components/ui/Button";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import axiosClient from "@/lib/axios";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency } from "@/utils/formatters";

interface DailyPointDto {
  date: string;
  revenue: number;
  orderCount: number;
  cancelledCount: number;
  returnCount: number;
}

interface TopProductDto {
  productId: number;
  productName: string;
  sku: string;
  quantitySold: number;
  revenue: number;
}

interface TimeSeriesAnalyticsDto {
  periodDays: number;
  totalRevenue: number;
  totalOrders: number;
  cancelledOrders: number;
  returnRequestsCount: number;
  cancellationRatePercent: number;
  returnRatePercent: number;
  series: DailyPointDto[];
  topProducts: TopProductDto[];
}

interface AnalyticsChartsPanelProps {
  scope: "admin" | "seller";
}

function downloadCsv(filename: string, rows: string[][]) {
  const csvBody = rows
    .map((r) => r.map((cell) => `"${String(cell).replace(/"/g, '""')}"`).join(","))
    .join("\r\n");
  const blob = new Blob(["\uFEFF" + csvBody], { type: "text/csv;charset=utf-8;" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  a.click();
  URL.revokeObjectURL(url);
}

export const AnalyticsChartsPanel: React.FC<AnalyticsChartsPanelProps> = ({ scope }) => {
  const [days, setDays] = useState(30);

  const endpoint =
    scope === "admin" ? "/api/v1/admin/dashboard/analytics" : "/api/v1/seller/dashboard/analytics";

  const analyticsQuery = useQuery({
    queryKey: [scope, "analytics", days],
    queryFn: async () => {
      const res = await axiosClient.get<TimeSeriesAnalyticsDto>(endpoint, { params: { days } });
      return res.data;
    },
  });

  const data = analyticsQuery.data;

  const handleExportCsv = () => {
    if (!data) return;
    const rows: string[][] = [
      ["Ngày", "Doanh thu (VND)", "Số đơn", "Đơn hủy", "Yêu cầu trả hàng"],
      ...data.series.map((p) => [
        p.date,
        String(p.revenue),
        String(p.orderCount),
        String(p.cancelledCount),
        String(p.returnCount),
      ]),
      [],
      ["Top sản phẩm bán chạy", "SKU", "Số lượng bán", "Doanh thu (VND)"],
      ...data.topProducts.map((tp) => [
        tp.productName,
        tp.sku,
        String(tp.quantitySold),
        String(tp.revenue),
      ]),
    ];
    downloadCsv(`bao-cao-${scope}-${days}ngay.csv`, rows);
  };

  return (
    <section className="ew-card" style={{ padding: "20px 22px", marginTop: "20px" }}>
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: "12px",
          marginBottom: "16px",
        }}
      >
        <div>
          <h2 style={{ margin: 0, fontSize: "17px", display: "flex", alignItems: "center", gap: "8px" }}>
            <TrendingUp size={18} color="var(--color-primary)" />
            <span>Phân tích kinh doanh theo thời gian ({scope === "admin" ? "Toàn sàn" : "Gian hàng"})</span>
          </h2>
          <p style={{ margin: "3px 0 0", fontSize: "12px", color: "var(--color-muted)" }}>
            Doanh thu thực, sản lượng đơn hàng, tỷ lệ hủy/hoàn và Top SKU bán chạy nhất.
          </p>
        </div>

        <div style={{ display: "flex", alignItems: "center", gap: "10px" }}>
          <div style={{ width: "145px" }}>
            <Select
              value={String(days)}
              onChange={(e) => setDays(Number(e.target.value))}
              options={[
                { value: "7", label: "7 ngày qua" },
                { value: "30", label: "30 ngày qua" },
                { value: "90", label: "90 ngày qua" },
              ]}
            />
          </div>
          <Button
            size="sm"
            variant="secondary"
            leftIcon={<Download size={14} />}
            disabled={!data}
            onClick={handleExportCsv}
          >
            Xuất CSV
          </Button>
        </div>
      </div>

      {analyticsQuery.isLoading ? (
        <Skeleton lines={6} height={26} gap={12} />
      ) : analyticsQuery.isError || !data ? (
        <ErrorState
          title="Không tải được dữ liệu phân tích"
          message={getErrorMessage(analyticsQuery.error)}
          onRetry={() => void analyticsQuery.refetch()}
        />
      ) : (
        <div style={{ display: "flex", flexDirection: "column", gap: "20px" }}>
          {/* KPI tóm tắt kỳ */}
          <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(170px, 1fr))", gap: "12px" }}>
            <div style={{ padding: "12px 14px", borderRadius: "10px", background: "#f8fafc", border: "1px solid var(--color-border)" }}>
              <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Doanh thu {days} ngày</div>
              <div className="ks-tabular" style={{ fontSize: "18px", fontWeight: 700, color: "var(--color-primary)", marginTop: "4px" }}>
                {formatCurrency(data.totalRevenue)}
              </div>
            </div>
            <div style={{ padding: "12px 14px", borderRadius: "10px", background: "#f8fafc", border: "1px solid var(--color-border)" }}>
              <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Tổng đơn trong kỳ</div>
              <div className="ks-tabular" style={{ fontSize: "18px", fontWeight: 700, marginTop: "4px" }}>
                {data.totalOrders}
              </div>
            </div>
            <div style={{ padding: "12px 14px", borderRadius: "10px", background: "#f8fafc", border: "1px solid var(--color-border)" }}>
              <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Tỷ lệ hủy đơn</div>
              <div className="ks-tabular" style={{ fontSize: "18px", fontWeight: 700, color: "#dc2626", marginTop: "4px" }}>
                {data.cancellationRatePercent}% ({data.cancelledOrders})
              </div>
            </div>
            <div style={{ padding: "12px 14px", borderRadius: "10px", background: "#f8fafc", border: "1px solid var(--color-border)" }}>
              <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Tỷ lệ yêu cầu trả hàng</div>
              <div className="ks-tabular" style={{ fontSize: "18px", fontWeight: 700, color: "#d97706", marginTop: "4px" }}>
                {data.returnRatePercent}% ({data.returnRequestsCount})
              </div>
            </div>
          </div>

          {/* 2 biểu đồ Recharts */}
          <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(320px, 1fr))", gap: "18px" }}>
            <div style={{ border: "1px solid var(--color-border)", borderRadius: "12px", padding: "14px" }}>
              <div style={{ fontWeight: 600, fontSize: "13px", marginBottom: "10px" }}>
                Biểu đồ Doanh thu theo ngày (VNĐ)
              </div>
              <div style={{ width: "100%", height: "250px" }}>
                <ResponsiveContainer width="100%" height="100%">
                  <AreaChart data={data.series}>
                    <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                    <XAxis dataKey="date" tick={{ fontSize: 11 }} tickFormatter={(d: string) => d.slice(5)} />
                    <YAxis tick={{ fontSize: 11 }} tickFormatter={(v: number) => `${Math.round(v / 1000)}k`} />
                    <Tooltip
                      formatter={(val) => [formatCurrency(Number(val ?? 0)), "Doanh thu"]}
                      labelFormatter={(lbl) => `Ngày ${String(lbl)}`}
                    />
                    <Area
                      type="monotone"
                      dataKey="revenue"
                      stroke="#0e7c66"
                      fill="#ccfbf1"
                      strokeWidth={2}
                    />
                  </AreaChart>
                </ResponsiveContainer>
              </div>
            </div>

            <div style={{ border: "1px solid var(--color-border)", borderRadius: "12px", padding: "14px" }}>
              <div style={{ fontWeight: 600, fontSize: "13px", marginBottom: "10px" }}>
                Sản lượng Đơn hàng / Hủy / Trả theo ngày
              </div>
              <div style={{ width: "100%", height: "250px" }}>
                <ResponsiveContainer width="100%" height="100%">
                  <BarChart data={data.series}>
                    <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
                    <XAxis dataKey="date" tick={{ fontSize: 11 }} tickFormatter={(d: string) => d.slice(5)} />
                    <YAxis tick={{ fontSize: 11 }} allowDecimals={false} />
                    <Tooltip labelFormatter={(lbl) => `Ngày ${String(lbl)}`} />
                    <Bar dataKey="orderCount" name="Tổng đơn" fill="#0e7c66" radius={[3, 3, 0, 0]} />
                    <Bar dataKey="cancelledCount" name="Đơn hủy" fill="#ef4444" radius={[3, 3, 0, 0]} />
                    <Bar dataKey="returnCount" name="Trả hàng" fill="#f59e0b" radius={[3, 3, 0, 0]} />
                  </BarChart>
                </ResponsiveContainer>
              </div>
            </div>
          </div>

          {/* Top sản phẩm bán chạy */}
          <div>
            <div style={{ fontWeight: 600, fontSize: "14px", marginBottom: "10px" }}>
              Top sản phẩm bán chạy nhất ({days} ngày qua)
            </div>
            {data.topProducts.length === 0 ? (
              <div style={{ fontSize: "13px", color: "var(--color-muted)" }}>
                Chưa phát sinh đơn hàng hợp lệ trong giai đoạn này.
              </div>
            ) : (
              <div style={{ overflowX: "auto" }}>
                <table className="ew-table">
                  <thead>
                    <tr>
                      <th>#</th>
                      <th>Sản phẩm</th>
                      <th>SKU</th>
                      <th style={{ textAlign: "right" }}>Số lượng bán</th>
                      <th style={{ textAlign: "right" }}>Doanh thu</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.topProducts.map((tp, idx) => (
                      <tr key={`${tp.productId}-${tp.sku}`}>
                        <td className="ks-tabular">{idx + 1}</td>
                        <td style={{ fontWeight: 600 }}>{tp.productName}</td>
                        <td><code>{tp.sku}</code></td>
                        <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 600 }}>{tp.quantitySold}</td>
                        <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 700, color: "var(--color-primary)" }}>
                          {formatCurrency(tp.revenue)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}
    </section>
  );
};
