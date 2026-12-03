import type {
  GridPoint2D,
  PickingRoute2DDto,
  PickingRouteStopDto,
  StockoutForecastItemDto,
  StockoutForecastSummaryDto,
  StockoutRiskLevel,
} from "@/types/ai";
import type {
  InventoryIssueRecordDto,
  InventoryRecordDto,
  SellerOrderRecordDto,
  StockMovementRecordDto,
} from "@/types/operations";

const AISLE_SPACING = 2;
const STANDARD_LOC_REGEX = /^([A-Z]+)-(\d+)-(\d+)$/i;

/**
 * 6A. Thuật toán Dự báo hết hàng 0-token (Weighted Moving Average 7d/30d)
 * đồng bộ 1:1 với StockoutForecastCalculator ở Backend (.NET 9),
 * chạy trực tiếp được trên dữ liệu operationsStore ở FE.
 */
export function computeStockoutForecastFromOperations(params: {
  inventory: InventoryRecordDto[];
  sellerOrders: SellerOrderRecordDto[];
  stockMovements: StockMovementRecordDto[];
  leadTimeDays?: number;
  targetCoverDays?: number;
  now?: Date;
}): StockoutForecastSummaryDto {
  const {
    inventory,
    sellerOrders,
    stockMovements,
    leadTimeDays = 3,
    targetCoverDays = 14,
    now = new Date(),
  } = params;

  const safeLeadTime = Math.max(1, Math.min(30, leadTimeDays));
  const safeWarningDays = Math.max(safeLeadTime + 4, 7);
  const safeTargetCover = Math.max(7, Math.min(90, targetCoverDays));
  const safetyDays = 3;

  const cutoff7Ms = now.getTime() - 7 * 86_400_000;
  const cutoff30Ms = now.getTime() - 30 * 86_400_000;

  // 1. Gom tồn kho khả dụng ở các vị trí bán được (isSellable) theo variantId
  const byVariant = new Map<
    number,
    {
      variantId: number;
      sku: string;
      productName: string;
      variantName: string;
      shopName: string;
      availableQuantity: number;
    }
  >();

  for (const row of inventory) {
    if (!row.isSellable) continue;
    const prev = byVariant.get(row.variantId);
    if (prev) {
      prev.availableQuantity += Math.max(0, row.availableQuantity);
    } else {
      byVariant.set(row.variantId, {
        variantId: row.variantId,
        sku: row.sku,
        productName: row.productName,
        variantName: row.variantName,
        shopName: row.shopName,
        availableQuantity: Math.max(0, row.availableQuantity),
      });
    }
  }

  // 2. Tính lượng tiêu thụ từ đơn bán hợp lệ (không bị Cancelled)
  const orderSales7 = new Map<number, number>();
  const orderSales30 = new Map<number, number>();
  const saleDays = new Map<number, Set<string>>();

  const recordSale = (variantId: number, qty: number, isoDate: string, target7: Map<number, number>, target30: Map<number, number>) => {
    const ts = Date.parse(isoDate);
    if (!Number.isFinite(ts) || ts < cutoff30Ms || qty <= 0) return;
    target30.set(variantId, (target30.get(variantId) ?? 0) + qty);
    if (ts >= cutoff7Ms) {
      target7.set(variantId, (target7.get(variantId) ?? 0) + qty);
    }
    const dayKey = new Date(ts).toISOString().slice(0, 10);
    let set = saleDays.get(variantId);
    if (!set) {
      set = new Set<string>();
      saleDays.set(variantId, set);
    }
    set.add(dayKey);
  };

  for (const order of sellerOrders) {
    if (order.status === "Cancelled") continue;
    for (const item of order.items) {
      recordSale(item.variantId, item.quantity, order.createdAt, orderSales7, orderSales30);
    }
  }

  // Kết hợp sổ cái StockMovements (movementType === "Issue") để phản ánh biến động xuất kho thực
  const moveSales7 = new Map<number, number>();
  const moveSales30 = new Map<number, number>();
  for (const m of stockMovements) {
    if (m.movementType === "Issue" && m.onHandChange < 0) {
      recordSale(m.variantId, Math.abs(m.onHandChange), m.createdAt, moveSales7, moveSales30);
    }
  }

  const items: StockoutForecastItemDto[] = [];

  for (const v of byVariant.values()) {
    const sold7 = Math.max(orderSales7.get(v.variantId) ?? 0, moveSales7.get(v.variantId) ?? 0);
    const sold30 = Math.max(orderSales30.get(v.variantId) ?? 0, moveSales30.get(v.variantId) ?? 0, sold7);
    const distinctDays = saleDays.get(v.variantId)?.size ?? 0;

    // Với dữ liệu vận hành chưa đủ 30 ngày, dùng mẫu số hợp lý để không làm phẳng tốc độ bán
    const denom7 = 7;
    const denom30 = distinctDays > 0 && distinctDays < 7 ? 7 : 30;
    const v7 = sold7 / denom7;
    const v30 = sold30 / denom30;
    const dailyVelocity = Math.round((0.6 * v7 + 0.4 * v30) * 100) / 100;

    let daysOfSupply: number | null;
    let estimatedStockoutDate: string | null;
    let riskLevel: StockoutRiskLevel;

    if (v.availableQuantity <= 0) {
      daysOfSupply = 0;
      estimatedStockoutDate = now.toISOString();
      riskLevel = "OutOfStock";
    } else if (dailyVelocity <= 0.0001) {
      daysOfSupply = null;
      estimatedStockoutDate = null;
      riskLevel = "NoDemand";
    } else {
      const dos = Math.floor(v.availableQuantity / dailyVelocity);
      daysOfSupply = dos;
      estimatedStockoutDate = new Date(now.getTime() + dos * 86_400_000).toISOString();
      riskLevel =
        dos <= safeLeadTime
          ? "Critical"
          : dos <= safeWarningDays
            ? "Warning"
            : "Safe";
    }

    const confidence =
      distinctDays >= 14 ? "High" : distinctDays >= 4 ? "Medium" : "Low";

    const targetUnits =
      dailyVelocity > 0
        ? Math.ceil(dailyVelocity * (safeTargetCover + safetyDays))
        : v.availableQuantity === 0
          ? 10
          : 0;
    const suggestedRestockQty = Math.max(0, targetUnits - v.availableQuantity);

    items.push({
      variantId: v.variantId,
      sku: v.sku,
      productName: v.productName,
      variantName: v.variantName,
      shopName: v.shopName,
      availableQuantity: v.availableQuantity,
      soldLast7Days: sold7,
      soldLast30Days: sold30,
      dailyVelocity,
      daysOfSupply,
      estimatedStockoutDate,
      riskLevel,
      confidence,
      suggestedRestockQty,
    });
  }

  const priority: Record<StockoutRiskLevel, number> = {
    OutOfStock: 0,
    Critical: 1,
    Warning: 2,
    Safe: 3,
    NoDemand: 4,
  };

  items.sort((a, b) => {
    if (priority[a.riskLevel] !== priority[b.riskLevel]) {
      return priority[a.riskLevel] - priority[b.riskLevel];
    }
    const dosA = a.daysOfSupply ?? Number.MAX_SAFE_INTEGER;
    const dosB = b.daysOfSupply ?? Number.MAX_SAFE_INTEGER;
    if (dosA !== dosB) return dosA - dosB;
    return b.dailyVelocity - a.dailyVelocity;
  });

  return {
    outOfStockCount: items.filter((i) => i.riskLevel === "OutOfStock").length,
    criticalCount: items.filter((i) => i.riskLevel === "Critical").length,
    warningCount: items.filter((i) => i.riskLevel === "Warning").length,
    safeCount: items.filter((i) => i.riskLevel === "Safe").length,
    noDemandCount: items.filter((i) => i.riskLevel === "NoDemand").length,
    items,
  };
}

/**
 * 6B. Thuật toán Tối ưu lộ trình soạn hàng 2D (0-token)
 * Parse động LocationCode (<Zone>-<Aisle>-<Slot>) + Aisle-Aware Manhattan + Nearest Neighbor + 2-Opt.
 */
interface InternalStop {
  locationId: number;
  locationCode: string;
  storageType: string;
  x: number;
  y: number;
  isUnmapped: boolean;
  items: PickingRouteStopDto["items"];
}

function aisleDistance(
  x1: number,
  y1: number,
  x2: number,
  y2: number,
  backCrossY: number
): number {
  if (x1 === x2) return Math.abs(y1 - y2);
  const horizontal = Math.abs(x1 - x2) * AISLE_SPACING;
  if (y1 === 0 || y2 === 0) return horizontal + Math.abs(y1 - y2);
  const viaFront = y1 + y2;
  const viaBack = backCrossY - y1 + (backCrossY - y2);
  return horizontal + Math.min(viaFront, viaBack);
}

function tourDistance(stops: InternalStop[], backCrossY: number): number {
  if (stops.length === 0) return 0;
  let total = aisleDistance(0, 0, stops[0].x, stops[0].y, backCrossY);
  for (let i = 0; i < stops.length - 1; i++) {
    total += aisleDistance(
      stops[i].x,
      stops[i].y,
      stops[i + 1].x,
      stops[i + 1].y,
      backCrossY
    );
  }
  const last = stops[stops.length - 1];
  total += aisleDistance(last.x, last.y, 0, 0, backCrossY);
  return total;
}

function buildNearestNeighbor(stops: InternalStop[], backCrossY: number): InternalStop[] {
  const remaining = [...stops];
  const tour: InternalStop[] = [];
  let curX = 0;
  let curY = 0;

  while (remaining.length > 0) {
    let bestIdx = 0;
    let bestDist = Number.POSITIVE_INFINITY;
    for (let i = 0; i < remaining.length; i++) {
      const d = aisleDistance(curX, curY, remaining[i].x, remaining[i].y, backCrossY);
      if (
        d < bestDist - 1e-6 ||
        (Math.abs(d - bestDist) <= 1e-6 &&
          remaining[i].locationCode.localeCompare(remaining[bestIdx].locationCode) < 0)
      ) {
        bestDist = d;
        bestIdx = i;
      }
    }
    const chosen = remaining.splice(bestIdx, 1)[0];
    tour.push(chosen);
    curX = chosen.x;
    curY = chosen.y;
  }

  return tour;
}

function improveTwoOpt(tour: InternalStop[], backCrossY: number): InternalStop[] {
  if (tour.length < 3) return tour;
  let best = [...tour];
  let bestDist = tourDistance(best, backCrossY);
  let improved = true;
  let iter = 50;

  while (improved && iter-- > 0) {
    improved = false;
    for (let i = 0; i < best.length - 1; i++) {
      for (let j = i + 1; j < best.length; j++) {
        const candidate = [
          ...best.slice(0, i),
          ...best.slice(i, j + 1).reverse(),
          ...best.slice(j + 1),
        ];
        const candDist = tourDistance(candidate, backCrossY);
        if (candDist + 1e-6 < bestDist) {
          best = candidate;
          bestDist = candDist;
          improved = true;
        }
      }
    }
  }
  return best;
}

function buildWaypoints(tour: InternalStop[], backCrossY: number): GridPoint2D[] {
  const pts: GridPoint2D[] = [{ x: 0, y: 0 }];
  const pushIfChanged = (x: number, y: number) => {
    const last = pts[pts.length - 1];
    if (last.x !== x || last.y !== y) pts.push({ x, y });
  };

  const appendLeg = (x1: number, y1: number, x2: number, y2: number) => {
    if (x1 === x2) {
      pushIfChanged(x2, y2);
      return;
    }
    if (y1 === 0) {
      pushIfChanged(x2, 0);
      pushIfChanged(x2, y2);
      return;
    }
    if (y2 === 0) {
      pushIfChanged(x1, 0);
      pushIfChanged(x2, 0);
      return;
    }
    const viaFront = y1 + y2;
    const viaBack = backCrossY - y1 + (backCrossY - y2);
    const crossY = viaFront <= viaBack ? 0 : backCrossY;
    pushIfChanged(x1, crossY);
    pushIfChanged(x2, crossY);
    pushIfChanged(x2, y2);
  };

  let px = 0;
  let py = 0;
  for (const s of tour) {
    appendLeg(px, py, s.x, s.y);
    px = s.x;
    py = s.y;
  }
  appendLeg(px, py, 0, 0);
  return pts;
}

export function optimizePickingRoute2D(issue: InventoryIssueRecordDto): PickingRoute2DDto {
  if (issue.details.length === 0) {
    return {
      issueId: issue.issueId,
      warehouseId: issue.warehouseId,
      gridCols: 1,
      gridRows: 1,
      startPoint: { x: 0, y: 0 },
      originalDistance: 0,
      optimizedDistance: 0,
      savedDistance: 0,
      savedPercent: 0,
      stops: [],
      pathWaypoints: [{ x: 0, y: 0 }],
    };
  }

  // Parse động LocationCode -> (Zone, Aisle, Slot)
  const parsedLocs: Array<{ locationId: number; zone: string; aisle: number; slot: number }> = [];
  const unmappedLocs: Array<{ locationId: number; code: string }> = [];
  const seenLoc = new Set<number>();

  for (const d of issue.details) {
    if (seenLoc.has(d.locationId)) continue;
    seenLoc.add(d.locationId);
    const m = STANDARD_LOC_REGEX.exec(d.locationCode.trim());
    if (m) {
      parsedLocs.push({
        locationId: d.locationId,
        zone: m[1].toUpperCase(),
        aisle: Math.max(1, Number(m[2])),
        slot: Math.max(1, Number(m[3])),
      });
    } else {
      unmappedLocs.push({ locationId: d.locationId, code: d.locationCode });
    }
  }

  const aisleKeys = Array.from(
    new Set(parsedLocs.map((p) => `${p.zone}:${String(p.aisle).padStart(4, "0")}`))
  ).sort();

  const colMap = new Map<string, number>();
  aisleKeys.forEach((key, idx) => colMap.set(key, idx + 1));

  const coordByLoc = new Map<number, { x: number; y: number; isUnmapped: boolean }>();
  for (const p of parsedLocs) {
    const key = `${p.zone}:${String(p.aisle).padStart(4, "0")}`;
    coordByLoc.set(p.locationId, {
      x: colMap.get(key) ?? 1,
      y: p.slot,
      isUnmapped: false,
    });
  }

  const fallbackCol = aisleKeys.length + 1;
  unmappedLocs
    .sort((a, b) => a.code.localeCompare(b.code))
    .forEach((u, idx) => {
      coordByLoc.set(u.locationId, { x: fallbackCol, y: idx + 1, isUnmapped: true });
    });

  // Gom các dòng cùng LocationId thành 1 điểm dừng
  const stopMap = new Map<number, InternalStop>();
  const rawStops: InternalStop[] = [];
  for (const d of issue.details) {
    let stop = stopMap.get(d.locationId);
    if (!stop) {
      const coord = coordByLoc.get(d.locationId) ?? { x: 1, y: 1, isUnmapped: true };
      stop = {
        locationId: d.locationId,
        locationCode: d.locationCode,
        storageType: d.storageType,
        x: coord.x,
        y: coord.y,
        isUnmapped: coord.isUnmapped,
        items: [],
      };
      stopMap.set(d.locationId, stop);
      rawStops.push(stop);
    }
    stop.items.push({
      issueDetailId: d.issueDetailId,
      variantId: d.variantId,
      sku: d.sku,
      barcode: d.barcode,
      productName: d.productName,
      quantity: d.quantity,
      pickedQuantity: d.pickedQuantity,
    });
  }

  const gridCols = Math.max(1, ...rawStops.map((s) => s.x));
  const gridRows = Math.max(1, ...rawStops.map((s) => s.y));
  const backCrossY = gridRows + 1;

  const originalDistance = tourDistance(rawStops, backCrossY);
  let optimized =
    rawStops.length <= 1
      ? rawStops
      : improveTwoOpt(buildNearestNeighbor(rawStops, backCrossY), backCrossY);
  let optimizedDistance = tourDistance(optimized, backCrossY);

  if (optimizedDistance > originalDistance + 1e-6) {
    optimized = rawStops;
    optimizedDistance = originalDistance;
  }

  const savedDistance = Math.max(0, originalDistance - optimizedDistance);
  const savedPercent =
    originalDistance > 0
      ? Math.round((savedDistance / originalDistance) * 1000) / 10
      : 0;

  return {
    issueId: issue.issueId,
    warehouseId: issue.warehouseId,
    gridCols,
    gridRows,
    startPoint: { x: 0, y: 0 },
    originalDistance: Math.round(originalDistance * 10) / 10,
    optimizedDistance: Math.round(optimizedDistance * 10) / 10,
    savedDistance: Math.round(savedDistance * 10) / 10,
    savedPercent,
    stops: optimized.map((s, idx) => ({
      stepOrder: idx + 1,
      locationId: s.locationId,
      locationCode: s.locationCode,
      storageType: s.storageType,
      x: s.x,
      y: s.y,
      isUnmapped: s.isUnmapped,
      items: s.items,
    })),
    pathWaypoints: buildWaypoints(optimized, backCrossY),
  };
}
