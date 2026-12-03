import React, { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { Clock, Flame, Package } from "lucide-react";
import { promotionService } from "@/services/promotion.service";
import { formatCurrency, resolveAssetUrl } from "@/utils/formatters";

function formatCountdown(targetIso: string, nowMs: number): string {
  const diffSec = Math.max(0, Math.floor((new Date(targetIso).getTime() - nowMs) / 1000));
  const hrs = Math.floor(diffSec / 3600);
  const mins = Math.floor((diffSec % 3600) / 60);
  const secs = diffSec % 60;
  return `${String(hrs).padStart(2, "0")}:${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
}

export const FlashSaleBanner: React.FC = () => {
  const [nowMs, setNowMs] = useState(() => Date.now());

  const flashSalesQuery = useQuery({
    queryKey: ["public", "flash-sales"],
    queryFn: () => promotionService.getActiveFlashSales(),
    staleTime: 30_000,
  });

  useEffect(() => {
    const timer = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const activeSale = flashSalesQuery.data?.find((f) => f.liveStatus === "Live" && f.items.length > 0)
    ?? flashSalesQuery.data?.find((f) => f.items.length > 0);

  if (!activeSale) return null;

  const isLive = activeSale.liveStatus === "Live";
  const countdownTarget = isLive ? activeSale.endTime : activeSale.startTime;

  return (
    <section
      style={{
        margin: "24px 0",
        padding: "20px 22px",
        borderRadius: "16px",
        background: "linear-gradient(135deg, #fff1f2 0%, #fffbeb 100%)",
        border: "1px solid #fecdd3",
      }}
      aria-label="Flash Sale"
    >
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
        <div style={{ display: "flex", alignItems: "center", gap: "10px" }}>
          <span
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: "6px",
              padding: "5px 12px",
              borderRadius: "999px",
              background: "#e11d48",
              color: "#fff",
              fontWeight: 700,
              fontSize: "13px",
            }}
          >
            <Flame size={15} /> FLASH SALE
          </span>
          <h2 style={{ margin: 0, fontSize: "19px", color: "#9f1239" }}>{activeSale.title}</h2>
        </div>

        <div
          className="ks-tabular"
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: "6px",
            background: "#1e293b",
            color: "#fff",
            padding: "6px 12px",
            borderRadius: "8px",
            fontSize: "13px",
            fontWeight: 700,
          }}
        >
          <Clock size={14} />
          <span>{isLive ? "Kết thúc sau" : "Mở bán sau"}: {formatCountdown(countdownTarget, nowMs)}</span>
        </div>
      </div>

      <div
        style={{
          display: "grid",
          gridTemplateColumns: "repeat(auto-fill, minmax(210px, 1fr))",
          gap: "14px",
        }}
      >
        {activeSale.items.slice(0, 6).map((item) => {
          const pctOff =
            item.originalPrice > 0
              ? Math.max(1, Math.round(((item.originalPrice - item.salePrice) / item.originalPrice) * 100))
              : 0;
          const soldPct = Math.min(100, Math.round((item.soldQuantity / Math.max(1, item.quantityLimit)) * 100));
          const thumb = resolveAssetUrl(item.thumbnailUrl);

          return (
            <Link
              key={item.flashSaleItemId}
              to={`/products/${item.productId}`}
              style={{
                background: "#fff",
                borderRadius: "12px",
                border: "1px solid #fecdd3",
                overflow: "hidden",
                textDecoration: "none",
                color: "inherit",
                display: "flex",
                flexDirection: "column",
              }}
            >
              <div style={{ position: "relative", height: "150px", background: "#f8fafc", display: "flex", alignItems: "center", justifyContent: "center" }}>
                {thumb ? (
                  <img src={thumb} alt={item.productName} style={{ width: "100%", height: "100%", objectFit: "cover" }} />
                ) : (
                  <Package size={32} color="#94a3b8" />
                )}
                {pctOff > 0 && (
                  <span
                    style={{
                      position: "absolute",
                      top: "8px",
                      left: "8px",
                      background: "#e11d48",
                      color: "#fff",
                      fontSize: "11px",
                      fontWeight: 700,
                      padding: "2px 7px",
                      borderRadius: "6px",
                    }}
                  >
                    -{pctOff}%
                  </span>
                )}
              </div>

              <div style={{ padding: "12px", display: "flex", flexDirection: "column", gap: "6px" }}>
                <div style={{ fontWeight: 600, fontSize: "13px", color: "var(--color-dark)", lineHeight: 1.35 }}>
                  {item.productName}
                </div>
                <div style={{ fontSize: "11px", color: "var(--color-muted)" }}>{item.variantName}</div>
                <div className="ks-tabular" style={{ display: "flex", alignItems: "baseline", gap: "8px" }}>
                  <strong style={{ fontSize: "16px", color: "#e11d48" }}>{formatCurrency(item.salePrice)}</strong>
                  <span style={{ fontSize: "12px", color: "#94a3b8", textDecoration: "line-through" }}>
                    {formatCurrency(item.originalPrice)}
                  </span>
                </div>
                <div style={{ height: "8px", background: "#ffe4e6", borderRadius: "999px", overflow: "hidden" }}>
                  <div style={{ width: `${Math.max(8, soldPct)}%`, height: "100%", background: "#e11d48" }} />
                </div>
                <div className="ks-tabular" style={{ fontSize: "11px", color: "#be123c", fontWeight: 600 }}>
                  {item.remainingQuantity > 0
                    ? `Đã bán ${item.soldQuantity}/${item.quantityLimit} suất`
                    : "Đã hết suất Flash Sale"}
                </div>
              </div>
            </Link>
          );
        })}
      </div>
    </section>
  );
};
