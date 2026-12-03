import React from "react";
import { MapPin, Route } from "lucide-react";
import type { PickingRoute2DDto, PickingRouteStopDto } from "@/types/ai";

export interface WarehousePickingMap2DProps {
  route: PickingRoute2DDto;
  enabled: boolean;
  onToggleEnabled: (next: boolean) => void;
}

export const WarehousePickingMap2D: React.FC<WarehousePickingMap2DProps> = ({
  route,
  enabled,
  onToggleEnabled,
}) => {
  const cellW = 128;
  const cellH = 66;
  const padX = 56;
  const padY = 42;

  const backCrossY = route.gridRows + 1;
  const width = padX * 2 + route.gridCols * cellW + 40;
  const height = padY * 2 + backCrossY * cellH + 20;

  const toSvgX = (gridX: number) => padX + gridX * cellW;
  const toSvgY = (gridY: number) => padY + gridY * cellH;

  const isStopDone = (stop: PickingRouteStopDto) =>
    stop.items.every((i) => i.pickedQuantity >= i.quantity);

  const nextStopOrder =
    route.stops.find((s) => !isStopDone(s))?.stepOrder ?? null;

  const polylinePoints = route.pathWaypoints
    .map((pt) => `${toSvgX(pt.x)},${toSvgY(pt.y)}`)
    .join(" ");

  return (
    <div
      className="ew-card"
      style={{
        padding: "16px 18px",
        marginBottom: "18px",
        display: "flex",
        flexDirection: "column",
        gap: "12px",
      }}
    >
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: "10px",
        }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: "8px", flexWrap: "wrap" }}>
          <Route size={18} color="#059669" />
          <strong style={{ fontSize: "0.96rem", color: "var(--color-dark)" }}>
            Lộ trình soạn hàng 2D (0-token · Nearest Neighbor + 2-Opt)
          </strong>
          <span
            style={{
              padding: "2px 9px",
              borderRadius: "999px",
              fontSize: "0.78rem",
              fontWeight: 700,
              background: route.savedPercent > 0 ? "#dcfce7" : "#f1f5f9",
              color: route.savedPercent > 0 ? "#166534" : "#475569",
            }}
          >
            {route.savedPercent > 0
              ? `Tiết kiệm ${route.savedPercent}% (${route.optimizedDistance} đv so với ${route.originalDistance} đv)`
              : `Tổng quãng đường tối ưu: ${route.optimizedDistance} đv`}
          </span>
        </div>

        <label
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: "6px",
            fontSize: "0.84rem",
            fontWeight: 600,
            cursor: "pointer",
          }}
        >
          <input
            type="checkbox"
            checked={enabled}
            onChange={(e) => onToggleEnabled(e.target.checked)}
          />
          Sắp xếp danh sách theo lộ trình tối ưu
        </label>
      </div>

      <div style={{ overflowX: "auto" }}>
        <svg
          width="100%"
          viewBox={`0 0 ${width} ${height}`}
          style={{
            minWidth: `${Math.min(width, 520)}px`,
            maxHeight: "290px",
            background: "#f8fafc",
            borderRadius: "10px",
            border: "1px solid #e2e8f0",
            display: "block",
          }}
          role="img"
          aria-label="Sơ đồ 2D lộ trình soạn hàng theo vị trí kệ"
        >
          <defs>
            <marker
              id="ew-route-arrow"
              markerWidth="7"
              markerHeight="7"
              refX="6"
              refY="3.5"
              orient="auto"
            >
              <polygon points="0 0, 7 3.5, 0 7" fill="#059669" />
            </marker>
          </defs>

          {/* Đường ngang đầu dãy (y=0) và cuối dãy (y=backCrossY) */}
          <line
            x1={toSvgX(0)}
            y1={toSvgY(0)}
            x2={toSvgX(route.gridCols)}
            y2={toSvgY(0)}
            stroke="#cbd5e1"
            strokeWidth={8}
            strokeLinecap="round"
          />
          <line
            x1={toSvgX(0)}
            y1={toSvgY(backCrossY)}
            x2={toSvgX(route.gridCols)}
            y2={toSvgY(backCrossY)}
            stroke="#e2e8f0"
            strokeWidth={6}
            strokeDasharray="6 4"
            strokeLinecap="round"
          />

          {/* Trục lối đi dọc từng dãy kệ */}
          {Array.from({ length: route.gridCols }).map((_, idx) => {
            const colX = idx + 1;
            return (
              <g key={colX}>
                <line
                  x1={toSvgX(colX)}
                  y1={toSvgY(0)}
                  x2={toSvgX(colX)}
                  y2={toSvgY(backCrossY)}
                  stroke="#e2e8f0"
                  strokeWidth={6}
                />
                <text
                  x={toSvgX(colX)}
                  y={toSvgY(0) - 14}
                  textAnchor="middle"
                  fontSize="11"
                  fontWeight="700"
                  fill="#64748b"
                >
                  Dãy {colX}
                </text>
              </g>
            );
          })}

          {/* Đường đi tối ưu đi dọc lối kệ */}
          {route.pathWaypoints.length > 1 && (
            <polyline
              points={polylinePoints}
              fill="none"
              stroke="#059669"
              strokeWidth={3}
              strokeDasharray="6 4"
              strokeLinejoin="round"
              markerMid="url(#ew-route-arrow)"
            />
          )}

          {/* Điểm xuất phát / Đóng gói PACK (0,0) */}
          <g>
            <rect
              x={toSvgX(0) - 34}
              y={toSvgY(0) - 16}
              width={68}
              height={32}
              rx={8}
              fill="#0f172a"
            />
            <text
              x={toSvgX(0)}
              y={toSvgY(0) + 4}
              textAnchor="middle"
              fontSize="11"
              fontWeight="800"
              fill="#ffffff"
            >
              PACK
            </text>
          </g>

          {/* Các điểm dừng lấy hàng */}
          {route.stops.map((stop) => {
            const done = isStopDone(stop);
            const isNext = !done && stop.stepOrder === nextStopOrder;
            const cx = toSvgX(stop.x);
            const cy = toSvgY(stop.y);
            const fill = done ? "#10b981" : isNext ? "#f59e0b" : "#2563eb";
            const totalQty = stop.items.reduce((s, i) => s + i.quantity, 0);
            const pickedQty = stop.items.reduce((s, i) => s + i.pickedQuantity, 0);

            return (
              <g key={stop.locationId}>
                <rect
                  x={cx - 44}
                  y={cy - 18}
                  width={88}
                  height={36}
                  rx={8}
                  fill="#ffffff"
                  stroke={fill}
                  strokeWidth={isNext ? 2.8 : 1.8}
                />
                <circle cx={cx - 30} cy={cy} r={10} fill={fill} />
                <text
                  x={cx - 30}
                  y={cy + 3.5}
                  textAnchor="middle"
                  fontSize="10.5"
                  fontWeight="800"
                  fill="#ffffff"
                >
                  {done ? "✓" : stop.stepOrder}
                </text>
                <text
                  x={cx + 8}
                  y={cy - 2}
                  textAnchor="middle"
                  fontSize="10.5"
                  fontWeight="800"
                  fill="#0f172a"
                >
                  {stop.locationCode}
                </text>
                <text
                  x={cx + 8}
                  y={cy + 11}
                  textAnchor="middle"
                  fontSize="9.5"
                  fontWeight="600"
                  fill="#475569"
                >
                  {pickedQty}/{totalQty} SP
                </text>
              </g>
            );
          })}
        </svg>
      </div>

      <div
        style={{
          display: "flex",
          flexWrap: "wrap",
          gap: "14px",
          fontSize: "0.79rem",
          color: "var(--color-muted)",
          alignItems: "center",
        }}
      >
        <span style={{ display: "inline-flex", alignItems: "center", gap: "5px" }}>
          <span style={{ width: 10, height: 10, borderRadius: "50%", background: "#f59e0b", display: "inline-block" }} />
          Kệ tiếp theo cần lấy
        </span>
        <span style={{ display: "inline-flex", alignItems: "center", gap: "5px" }}>
          <span style={{ width: 10, height: 10, borderRadius: "50%", background: "#2563eb", display: "inline-block" }} />
          Kệ sắp tới theo lộ trình
        </span>
        <span style={{ display: "inline-flex", alignItems: "center", gap: "5px" }}>
          <span style={{ width: 10, height: 10, borderRadius: "50%", background: "#10b981", display: "inline-block" }} />
          Đã quét đủ
        </span>
        {nextStopOrder !== null && (
          <span
            style={{
              marginLeft: "auto",
              display: "inline-flex",
              alignItems: "center",
              gap: "4px",
              fontWeight: 700,
              color: "#b45309",
            }}
          >
            <MapPin size={14} />
            Điểm tiếp theo: Bước #{nextStopOrder} —{" "}
            {route.stops.find((s) => s.stepOrder === nextStopOrder)?.locationCode}
          </span>
        )}
      </div>
    </div>
  );
};
