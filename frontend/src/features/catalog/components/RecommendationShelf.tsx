import React, { useEffect } from "react";
import { Flame, Package, Sparkles, Star, Store } from "lucide-react";
import { Link } from "react-router-dom";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { Skeleton } from "@/components/ui/Skeleton";
import type {
  PersonalizedRecommendationItemDto,
  RecommendationSourceType,
} from "@/types/ai";
import {
  trackRecommendationClick,
  trackRecommendationImpression,
} from "@/utils/behaviorTracker";
import { formatPriceRange } from "@/utils/catalogHelpers";
import { formatCurrency, resolveAssetUrl } from "@/utils/formatters";

export interface RecommendationShelfProps {
  title: string;
  subtitle?: string;
  source: RecommendationSourceType;
  items: PersonalizedRecommendationItemDto[];
  isLoading: boolean;
  isError: boolean;
  error?: unknown;
  onRetry?: () => void;
  tags?: string[];
  headerRight?: React.ReactNode;
  emptyTitle?: string;
  emptyDescription?: string;
  hideWhenEmpty?: boolean;
  skeletonCount?: number;
  showConfidenceBadge?: boolean;
}

export const RecommendationShelf: React.FC<RecommendationShelfProps> = ({
  title,
  subtitle,
  source,
  items,
  isLoading,
  isError,
  error,
  onRetry,
  tags,
  headerRight,
  emptyTitle,
  emptyDescription,
  hideWhenEmpty = false,
  skeletonCount = 4,
  showConfidenceBadge = false,
}) => {
  useEffect(() => {
    if (!isLoading && !isError && items.length > 0) {
      trackRecommendationImpression(
        source,
        items.map((i) => i.productId)
      );
    }
  }, [isLoading, isError, items, source]);

  if (!isLoading && !isError && items.length === 0 && hideWhenEmpty) {
    return null;
  }

  return (
    <section
      style={{
        marginTop: "28px",
        marginBottom: "8px",
      }}
      aria-label={title}
    >
      <div className="ks-section-head" style={{ alignItems: "flex-end", gap: "12px" }}>
        <div>
          <h2
            className="ks-section-title"
            style={{ display: "inline-flex", alignItems: "center", gap: "8px" }}
          >
            <Sparkles size={19} color="var(--color-primary, #059669)" aria-hidden="true" />
            <span>{title}</span>
          </h2>
          {subtitle && <p className="ks-section-subtitle">{subtitle}</p>}
          {tags && tags.length > 0 && (
            <div
              style={{
                display: "flex",
                flexWrap: "wrap",
                gap: "6px",
                marginTop: "8px",
              }}
            >
              {tags.map((tag) => (
                <span
                  key={tag}
                  style={{
                    fontSize: "0.75rem",
                    fontWeight: 600,
                    padding: "3px 10px",
                    borderRadius: "999px",
                    backgroundColor: "var(--color-accent-soft, #ecfdf5)",
                    color: "var(--color-primary, #047857)",
                    border: "1px solid #bbf7d0",
                  }}
                >
                  {tag}
                </span>
              ))}
            </div>
          )}
        </div>
        {headerRight}
      </div>

      {isLoading ? (
        <div
          style={{
            display: "grid",
            gridTemplateColumns: "repeat(auto-fill, minmax(225px, 1fr))",
            gap: "16px",
          }}
        >
          {Array.from({ length: skeletonCount }).map((_, idx) => (
            <div
              key={idx}
              className="ew-card"
              style={{ padding: "14px", display: "flex", flexDirection: "column", gap: "10px" }}
            >
              <Skeleton height={160} />
              <Skeleton width="65%" height={14} />
              <Skeleton width="90%" height={16} />
              <Skeleton width="45%" height={20} />
            </div>
          ))}
        </div>
      ) : isError ? (
        <div className="ew-card">
          <ErrorState
            title={`Không thể tải "${title}"`}
            error={error}
            onRetry={onRetry}
          />
        </div>
      ) : items.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            title={emptyTitle ?? "Chưa có sản phẩm gợi ý"}
            description={
              emptyDescription ??
              "Hãy khám phá thêm các sản phẩm trên sàn để hệ thống hiểu rõ hơn sở thích của bạn."
            }
          />
        </div>
      ) : (
        <div
          style={{
            display: "grid",
            gridTemplateColumns: "repeat(auto-fill, minmax(225px, 1fr))",
            gap: "16px",
          }}
        >
          {items.map((item) => {
            const img = resolveAssetUrl(item.primaryImageUrl);
            const displayPrice =
              item.hasActiveFlashSale && item.flashSalePrice !== null
                ? formatCurrency(item.flashSalePrice)
                : formatPriceRange(item.minPrice, item.maxPrice);

            return (
              <Link
                key={`${source}-${item.productId}`}
                to={`/products/${item.productId}`}
                onClick={() => trackRecommendationClick(item.productId, source)}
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
                      loading="lazy"
                      style={{ width: "100%", height: "100%", objectFit: "cover" }}
                    />
                  ) : (
                    <Package size={32} color="#94a3b8" aria-hidden="true" />
                  )}

                  {item.matchReason && (
                    <span
                      title={item.matchReason}
                      style={{
                        position: "absolute",
                        top: "8px",
                        left: "8px",
                        maxWidth: "calc(100% - 16px)",
                        overflow: "hidden",
                        textOverflow: "ellipsis",
                        whiteSpace: "nowrap",
                        fontSize: "0.71rem",
                        fontWeight: 600,
                        padding: "3px 8px",
                        borderRadius: "999px",
                        background: "rgba(15, 23, 42, 0.78)",
                        color: "#ffffff",
                      }}
                    >
                      {item.matchReason}
                    </span>
                  )}

                  {item.hasActiveFlashSale && (
                    <span
                      style={{
                        position: "absolute",
                        bottom: "8px",
                        left: "8px",
                        display: "inline-flex",
                        alignItems: "center",
                        gap: "4px",
                        fontSize: "0.71rem",
                        fontWeight: 700,
                        padding: "2px 8px",
                        borderRadius: "999px",
                        background: "#dc2626",
                        color: "#ffffff",
                      }}
                    >
                      <Flame size={11} aria-hidden="true" />
                      <span>Flash Sale</span>
                    </span>
                  )}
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
                      fontSize: "0.75rem",
                      color: "var(--color-muted, #64748b)",
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                      whiteSpace: "nowrap",
                    }}
                  >
                    {item.categoryName}
                  </div>

                  <div
                    style={{
                      fontSize: "0.92rem",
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
                    className="ks-tabular"
                    style={{
                      display: "flex",
                      alignItems: "baseline",
                      gap: "8px",
                      marginTop: "auto",
                      paddingTop: "4px",
                    }}
                  >
                    <span
                      style={{
                        fontSize: "0.98rem",
                        fontWeight: 700,
                        color: item.hasActiveFlashSale ? "#dc2626" : "#059669",
                      }}
                    >
                      {displayPrice}
                    </span>
                    {item.hasActiveFlashSale &&
                      item.minPrice !== null &&
                      item.flashSalePrice !== null &&
                      item.flashSalePrice < item.minPrice && (
                        <span
                          style={{
                            fontSize: "0.76rem",
                            color: "#94a3b8",
                            textDecoration: "line-through",
                          }}
                        >
                          {formatCurrency(item.minPrice)}
                        </span>
                      )}
                  </div>

                  <div
                    style={{
                      display: "flex",
                      alignItems: "center",
                      justifyContent: "space-between",
                      gap: "6px",
                      fontSize: "0.76rem",
                      color: "var(--color-muted, #64748b)",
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
                      <Store size={12} aria-hidden="true" />
                      {item.shopName}
                    </span>

                    {item.reviewCount > 0 ? (
                      <span
                        className="ks-tabular"
                        style={{
                          display: "inline-flex",
                          alignItems: "center",
                          gap: "3px",
                          flexShrink: 0,
                          fontWeight: 600,
                          color: "#b45309",
                        }}
                      >
                        <Star size={12} fill="#f59e0b" color="#f59e0b" aria-hidden="true" />
                        {item.averageRating.toFixed(1)} ({item.reviewCount})
                      </span>
                    ) : (
                      <span
                        style={{
                          flexShrink: 0,
                          fontWeight: 600,
                          color: item.inStock ? "#15803d" : "#b91c1c",
                        }}
                      >
                        {item.inStock ? `Còn ${item.totalAvailableQuantity}` : "Hết hàng"}
                      </span>
                    )}
                  </div>

                  {showConfidenceBadge &&
                    item.confidence !== null &&
                    item.confidence !== undefined &&
                    item.confidence > 0 && (
                      <div
                        className="ks-tabular"
                        style={{
                          fontSize: "0.72rem",
                          fontWeight: 600,
                          color: "#047857",
                          background: "#ecfdf5",
                          border: "1px solid #d1fae5",
                          borderRadius: "6px",
                          padding: "3px 7px",
                          marginTop: "2px",
                        }}
                      >
                        Tỷ lệ mua kèm: {Math.round(item.confidence * 100)}%
                        {item.lift && item.lift > 1 ? ` · Lift ${item.lift.toFixed(1)}x` : ""}
                      </div>
                    )}
                </div>
              </Link>
            );
          })}
        </div>
      )}
    </section>
  );
};
