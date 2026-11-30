import React, { useEffect } from "react";
import { useQuery } from "@tanstack/react-query";
import { Package, Sparkles, Store } from "lucide-react";
import { Link } from "react-router-dom";
import { Skeleton } from "@/components/ui/Skeleton";
import { aiService } from "@/services/ai.service";
import {
  trackRecommendationClick,
  trackRecommendationImpression,
} from "@/utils/behaviorTracker";
import { formatPriceRange } from "@/utils/catalogHelpers";
import { resolveAssetUrl } from "@/utils/formatters";

export interface RelatedProductsSectionProps {
  productId: number;
  limit?: number;
}

export const RelatedProductsSection: React.FC<RelatedProductsSectionProps> = ({
  productId,
  limit = 8,
}) => {
  const { data, isLoading, isError } = useQuery({
    queryKey: ["products", "related", productId, limit],
    queryFn: () => aiService.getRelatedProducts(productId, limit),
    enabled: productId > 0,
    staleTime: 5 * 60 * 1000,
    retry: 1,
  });

  useEffect(() => {
    if (data && data.length > 0) {
      trackRecommendationImpression(
        "related",
        data.map((i) => i.productId)
      );
    }
  }, [data]);

  if (isError) return null;
  if (!isLoading && (!data || data.length === 0)) return null;

  return (
    <section
      style={{
        marginTop: "32px",
        paddingTop: "24px",
        borderTop: "1px solid var(--color-border, #e2e8f0)",
      }}
    >
      <div
        style={{
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          marginBottom: "16px",
        }}
      >
        <h2
          style={{
            margin: 0,
            fontSize: "1.2rem",
            fontWeight: 700,
            color: "var(--color-dark, #0f172a)",
            display: "inline-flex",
            alignItems: "center",
            gap: "8px",
          }}
        >
          <Sparkles size={18} color="#059669" />
          <span>Sản phẩm liên quan</span>
        </h2>
        <span style={{ fontSize: "0.82rem", color: "var(--color-muted)" }}>
          Gợi ý theo hành vi mua sắm &amp; danh mục
        </span>
      </div>

      {isLoading ? (
        <div
          style={{
            display: "grid",
            gridTemplateColumns: "repeat(auto-fill, minmax(220px, 1fr))",
            gap: "16px",
          }}
        >
          {Array.from({ length: 4 }).map((_, idx) => (
            <div key={idx} className="ew-card" style={{ padding: "14px" }}>
              <Skeleton lines={4} height={20} gap={10} />
            </div>
          ))}
        </div>
      ) : (
        <div
          style={{
            display: "grid",
            gridTemplateColumns: "repeat(auto-fill, minmax(220px, 1fr))",
            gap: "16px",
          }}
        >
          {data?.map((item) => {
            const img = resolveAssetUrl(item.primaryImageUrl);
            return (
              <Link
                key={item.productId}
                to={`/products/${item.productId}`}
                onClick={() => trackRecommendationClick(item.productId, "related")}
                className="ew-card"
                style={{
                  textDecoration: "none",
                  color: "inherit",
                  overflow: "hidden",
                  display: "flex",
                  flexDirection: "column",
                  transition: "transform 0.15s ease, box-shadow 0.15s ease",
                }}
              >
                <div
                  style={{
                    position: "relative",
                    width: "100%",
                    aspectRatio: "4 / 3",
                    background: "#f1f5f9",
                    display: "flex",
                    alignItems: "center",
                    justifyContent: "center",
                    overflow: "hidden",
                  }}
                >
                  {img ? (
                    <img
                      src={img}
                      alt={item.productName}
                      style={{ width: "100%", height: "100%", objectFit: "cover" }}
                    />
                  ) : (
                    <Package size={32} color="#94a3b8" />
                  )}

                  <span
                    style={{
                      position: "absolute",
                      top: "8px",
                      left: "8px",
                      fontSize: "0.72rem",
                      fontWeight: 600,
                      padding: "2px 8px",
                      borderRadius: "999px",
                      background: "rgba(15, 23, 42, 0.72)",
                      color: "#ffffff",
                    }}
                  >
                    {item.matchReason}
                  </span>
                </div>

                <div
                  style={{
                    padding: "12px",
                    display: "flex",
                    flexDirection: "column",
                    gap: "6px",
                    flex: 1,
                  }}
                >
                  <div
                    style={{
                      fontSize: "0.9rem",
                      fontWeight: 600,
                      lineHeight: 1.35,
                      color: "var(--color-dark, #0f172a)",
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                      display: "-webkit-box",
                      WebkitLineClamp: 2,
                      WebkitBoxOrient: "vertical",
                    }}
                  >
                    {item.productName}
                  </div>

                  <div
                    style={{
                      fontSize: "0.95rem",
                      fontWeight: 700,
                      color: "#059669",
                      marginTop: "auto",
                    }}
                  >
                    {formatPriceRange(item.minPrice, item.maxPrice)}
                  </div>

                  <div
                    style={{
                      display: "flex",
                      justifyContent: "space-between",
                      alignItems: "center",
                      gap: "6px",
                      fontSize: "0.76rem",
                      color: "var(--color-muted)",
                    }}
                  >
                    <span
                      style={{
                        display: "inline-flex",
                        alignItems: "center",
                        gap: "4px",
                        overflow: "hidden",
                        textOverflow: "ellipsis",
                        whiteSpace: "nowrap",
                      }}
                    >
                      <Store size={12} />
                      {item.shopName}
                    </span>
                    <span
                      style={{
                        flexShrink: 0,
                        fontWeight: 600,
                        color: item.inStock ? "#15803d" : "#b91c1c",
                      }}
                    >
                      {item.inStock ? "Còn hàng" : "Hết hàng"}
                    </span>
                  </div>
                </div>
              </Link>
            );
          })}
        </div>
      )}
    </section>
  );
};
