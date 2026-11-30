import React, { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { MessageSquare, Star } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { Pagination } from "@/components/ui/Pagination";
import { Skeleton } from "@/components/ui/Skeleton";
import { reviewService } from "@/services/review.service";
import { formatDate, resolveAssetUrl } from "@/utils/formatters";

interface ProductReviewsSectionProps {
  productId: number;
}

function renderStars(rating: number, size = 15) {
  return (
    <span
      style={{ display: "inline-flex", alignItems: "center", gap: "2px", color: "#f59e0b" }}
      aria-label={`${rating} trên 5 sao`}
    >
      {[1, 2, 3, 4, 5].map((star) => (
        <Star
          key={star}
          size={size}
          fill={star <= Math.round(rating) ? "#f59e0b" : "none"}
          stroke={star <= Math.round(rating) ? "#f59e0b" : "#cbd5e1"}
        />
      ))}
    </span>
  );
}

export const ProductReviewsSection: React.FC<ProductReviewsSectionProps> = ({ productId }) => {
  const [page, setPage] = useState(1);

  const reviewsQuery = useQuery({
    queryKey: ["product", productId, "reviews", page],
    queryFn: () => reviewService.getProductReviews(productId, { page, pageSize: 8 }),
    enabled: Number.isFinite(productId) && productId > 0,
  });

  const data = reviewsQuery.data;
  const reviews = data?.reviews.items ?? [];

  return (
    <section
      className="ew-card"
      style={{ marginTop: "28px", padding: "22px 24px" }}
      aria-label="Đánh giá sản phẩm"
    >
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: "12px",
          paddingBottom: "16px",
          borderBottom: "1px solid var(--color-border)",
          marginBottom: "16px",
        }}
      >
        <div>
          <h2 className="ew-section-heading" style={{ margin: 0 }}>
            Đánh giá từ người mua đã nhận hàng
          </h2>
          <p style={{ margin: "4px 0 0", fontSize: "13px", color: "var(--color-muted)" }}>
            Chỉ khách hàng đã hoàn tất nhận hàng mới có thể gửi đánh giá xác thực.
          </p>
        </div>

        {data && (
          <div style={{ display: "flex", alignItems: "center", gap: "12px" }}>
            <div style={{ textAlign: "right" }}>
              <div
                className="ks-tabular"
                style={{ fontSize: "24px", fontWeight: 700, color: "var(--color-dark)", lineHeight: 1 }}
              >
                {data.totalReviews > 0 ? data.averageRating.toFixed(1) : "—"}{" "}
                <span style={{ fontSize: "14px", fontWeight: 500, color: "var(--color-muted)" }}>
                  / 5
                </span>
              </div>
              <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "4px" }}>
                {data.totalReviews} đánh giá
              </div>
            </div>
            {renderStars(data.averageRating, 18)}
          </div>
        )}
      </div>

      {reviewsQuery.isLoading ? (
        <Skeleton lines={4} height={22} gap={12} />
      ) : reviewsQuery.isError ? (
        <ErrorState
          title="Không tải được đánh giá"
          message="Đã xảy ra lỗi khi tải danh sách đánh giá sản phẩm."
          onRetry={() => void reviewsQuery.refetch()}
        />
      ) : reviews.length === 0 ? (
        <EmptyState
          icon={<MessageSquare size={34} />}
          title="Chưa có đánh giá nào"
          description="Hãy là người đầu tiên chia sẻ trải nghiệm sau khi nhận sản phẩm này."
        />
      ) : (
        <div style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          {reviews.map((review) => (
            <article
              key={review.reviewId}
              style={{
                padding: "14px 16px",
                borderRadius: "10px",
                border: "1px solid var(--color-border)",
                background: "var(--color-surface, #fff)",
              }}
            >
              <div
                style={{
                  display: "flex",
                  justifyContent: "space-between",
                  alignItems: "center",
                  flexWrap: "wrap",
                  gap: "8px",
                  marginBottom: "8px",
                }}
              >
                <div style={{ display: "flex", alignItems: "center", gap: "10px" }}>
                  <strong style={{ fontSize: "14px", color: "var(--color-dark)" }}>
                    {review.customerName}
                  </strong>
                  {renderStars(review.rating, 14)}
                  <span
                    style={{
                      fontSize: "12px",
                      color: "var(--color-muted)",
                      padding: "2px 8px",
                      borderRadius: "999px",
                      background: "var(--color-bg-subtle, #f1f5f9)",
                    }}
                  >
                    SKU: {review.sku}
                  </span>
                </div>
                <span style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                  {formatDate(review.createdAt)}
                </span>
              </div>

              <p
                style={{
                  margin: 0,
                  fontSize: "14px",
                  color: "var(--color-text)",
                  lineHeight: 1.6,
                  whiteSpace: "pre-line",
                }}
              >
                {review.comment?.trim() || "Khách hàng đã đánh giá bằng số sao."}
              </p>

              {review.imageUrls && review.imageUrls.length > 0 && (
                <div style={{ display: "flex", gap: "8px", flexWrap: "wrap", marginTop: "10px" }}>
                  {review.imageUrls.map((url, idx) => (
                    <a
                      key={idx}
                      href={resolveAssetUrl(url)}
                      target="_blank"
                      rel="noreferrer"
                      style={{
                        width: "68px",
                        height: "68px",
                        borderRadius: "8px",
                        overflow: "hidden",
                        border: "1px solid var(--color-border)",
                        display: "block",
                      }}
                    >
                      <img
                        src={resolveAssetUrl(url)}
                        alt={`Ảnh đánh giá ${idx + 1}`}
                        style={{ width: "100%", height: "100%", objectFit: "cover" }}
                      />
                    </a>
                  ))}
                </div>
              )}
            </article>
          ))}

          {data && data.reviews.totalPages > 1 && (
            <Pagination
              page={data.reviews.page}
              pageSize={data.reviews.pageSize}
              totalItems={data.reviews.totalItems}
              totalPages={data.reviews.totalPages}
              onPageChange={(nextPage) => setPage(nextPage)}
            />
          )}
        </div>
      )}
    </section>
  );
};
