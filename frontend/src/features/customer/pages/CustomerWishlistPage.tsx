import React from "react";
import { Link } from "react-router-dom";
import { Eye, Heart, Package, Trash2 } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { Button } from "@/components/ui/Button";
import { Skeleton } from "@/components/ui/Skeleton";
import { ROUTES } from "@/constants/routes";
import {
  useMyWishlist,
  useToggleWishlistMutation,
} from "@/features/customer/hooks/useWishlist";
import { useToast } from "@/hooks/useToast";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate, resolveAssetUrl } from "@/utils/formatters";

export const CustomerWishlistPage: React.FC = () => {
  const toast = useToast();
  const wishlistQuery = useMyWishlist();
  const toggleMutation = useToggleWishlistMutation();

  const items = wishlistQuery.data?.items ?? [];

  const handleRemove = async (productId: number, productName: string) => {
    try {
      await toggleMutation.mutateAsync({ productId, currentlyWishlisted: true });
      toast.success(`Đã bỏ "${productName}" khỏi danh sách yêu thích.`);
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  return (
    <div className="ew-card" style={{ padding: "22px 24px" }}>
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          marginBottom: "18px",
          paddingBottom: "14px",
          borderBottom: "1px solid var(--color-border)",
        }}
      >
        <div>
          <h1 style={{ margin: 0, fontSize: "20px" }}>Sản phẩm yêu thích</h1>
          <p style={{ margin: "4px 0 0", fontSize: "13px", color: "var(--color-muted)" }}>
            Lưu nhanh các sản phẩm bạn quan tâm để theo dõi giá và mua sau ({items.length} sản phẩm).
          </p>
        </div>
        <Link to={ROUTES.PRODUCTS} className="ew-btn ew-btn--secondary ew-btn--sm">
          Khám phá thêm
        </Link>
      </div>

      {wishlistQuery.isLoading ? (
        <Skeleton lines={5} height={24} gap={12} />
      ) : wishlistQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách yêu thích"
          message={getErrorMessage(wishlistQuery.error)}
          onRetry={() => void wishlistQuery.refetch()}
        />
      ) : items.length === 0 ? (
        <EmptyState
          icon={<Heart size={38} />}
          title="Danh sách yêu thích đang trống"
          description="Nhấn vào biểu tượng trái tim trên sản phẩm bất kỳ để lưu lại tại đây."
          action={
            <Link to={ROUTES.PRODUCTS} className="ew-btn ew-btn--primary ew-btn--md">
              Xem sản phẩm
            </Link>
          }
        />
      ) : (
        <div
          style={{
            display: "grid",
            gridTemplateColumns: "repeat(auto-fill, minmax(230px, 1fr))",
            gap: "16px",
          }}
        >
          {items.map((item) => {
            const imgSrc = resolveAssetUrl(item.thumbnailUrl);
            return (
              <article
                key={item.wishlistItemId}
                style={{
                  border: "1px solid var(--color-border)",
                  borderRadius: "12px",
                  overflow: "hidden",
                  display: "flex",
                  flexDirection: "column",
                  background: "#fff",
                }}
              >
                <Link
                  to={`/products/${item.productId}`}
                  style={{
                    height: "170px",
                    background: "#f8fafc",
                    display: "flex",
                    alignItems: "center",
                    justifyContent: "center",
                    overflow: "hidden",
                  }}
                >
                  {imgSrc ? (
                    <img
                      src={imgSrc}
                      alt={item.productName}
                      style={{ width: "100%", height: "100%", objectFit: "cover" }}
                    />
                  ) : (
                    <Package size={32} color="#94a3b8" />
                  )}
                </Link>

                <div style={{ padding: "12px 14px", display: "flex", flexDirection: "column", gap: "8px", flex: 1 }}>
                  <Link
                    to={`/products/${item.productId}`}
                    style={{
                      fontWeight: 600,
                      fontSize: "14px",
                      color: "var(--color-dark)",
                      textDecoration: "none",
                      lineHeight: 1.4,
                    }}
                  >
                    {item.productName}
                  </Link>

                  <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-primary)", fontSize: "15px" }}>
                    {item.minPrice !== null ? `Từ ${formatCurrency(item.minPrice)}` : "Liên hệ"}
                  </div>

                  <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                    Đã lưu: {formatDate(item.addedAt)}
                  </div>

                  <div style={{ display: "flex", gap: "8px", marginTop: "auto", paddingTop: "6px" }}>
                    <Link
                      to={`/products/${item.productId}`}
                      className="ew-btn ew-btn--primary ew-btn--sm"
                      style={{ flex: 1, justifyContent: "center" }}
                    >
                      <Eye size={14} />
                      <span>Xem SP</span>
                    </Link>
                    <Button
                      size="sm"
                      variant="danger"
                      aria-label={`Bỏ yêu thích ${item.productName}`}
                      loading={
                        toggleMutation.isPending &&
                        toggleMutation.variables?.productId === item.productId
                      }
                      onClick={() => void handleRemove(item.productId, item.productName)}
                    >
                      <Trash2 size={14} />
                    </Button>
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}
    </div>
  );
};
