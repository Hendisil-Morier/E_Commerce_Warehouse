import React, { useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { Eye, Heart, Package, Store, Warehouse } from "lucide-react";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import {
  useMyWishlist,
  useToggleWishlistMutation,
} from "@/features/customer/hooks/useWishlist";
import { useToast } from "@/hooks/useToast";
import { useAuthStore } from "@/stores/authStore";
import type { PublicProductListItemDto } from "@/types/catalog";
import { formatPriceRange, resolveStockStatusKey } from "@/utils/catalogHelpers";
import { getErrorMessage } from "@/utils/errorHandler";
import { resolveAssetUrl } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

export interface ProductCardProps {
  product: PublicProductListItemDto;
}

export const ProductCard: React.FC<ProductCardProps> = ({ product }) => {
  const navigate = useNavigate();
  const toast = useToast();
  const { isAuthenticated, user } = useAuthStore();
  const isCustomer = isAuthenticated && hasRole(user, ROLES.CUSTOMER);
  const wishlistQuery = useMyWishlist();
  const toggleWishlist = useToggleWishlistMutation();
  const isWishlisted = Boolean(
    wishlistQuery.data?.items.some((i) => i.productId === product.productId)
  );

  const thumbnail = resolveAssetUrl(product.thumbnailUrl);
  const [failedThumbnail, setFailedThumbnail] = useState<string | null>(null);
  const showImage = Boolean(thumbnail) && failedThumbnail !== thumbnail;
  const stockStatus = resolveStockStatusKey(
    product.inStock,
    product.availableQuantity
  );
  const detailPath = `/products/${product.productId}`;
  const shopPath = `/shops/${product.shopId}`;

  const handleWishlistClick = async (e: React.MouseEvent) => {
    e.preventDefault();
    e.stopPropagation();
    if (!isAuthenticated) {
      toast.info("Vui lòng đăng nhập tài khoản Khách hàng để lưu sản phẩm yêu thích.");
      navigate(ROUTES.LOGIN);
      return;
    }
    if (!isCustomer) {
      toast.error("Tài khoản hiện tại không có quyền Khách hàng.");
      return;
    }
    try {
      await toggleWishlist.mutateAsync({
        productId: product.productId,
        currentlyWishlisted: isWishlisted,
      });
      toast.success(
        isWishlisted
          ? `Đã bỏ "${product.productName}" khỏi yêu thích.`
          : `Đã lưu "${product.productName}" vào yêu thích.`
      );
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  return (
    <article className="ks-product-card">
      <Link to={detailPath} className="ks-product-media" aria-label={product.productName}>
        <div className="ks-product-badge-anchor">
          <span className="ks-warehouse-tag">
            <Warehouse size={12} aria-hidden="true" />
            <span>Kho sàn</span>
          </span>
          <div style={{ display: "inline-flex", alignItems: "center", gap: "6px" }}>
            <StatusBadge status={stockStatus} size="sm" />
            <button
              type="button"
              onClick={(e) => void handleWishlistClick(e)}
              aria-label={isWishlisted ? "Bỏ yêu thích" : "Thêm vào yêu thích"}
              title={isWishlisted ? "Bỏ yêu thích" : "Thêm vào yêu thích"}
              style={{
                width: "28px",
                height: "28px",
                borderRadius: "999px",
                border: "1px solid rgba(15, 23, 42, 0.12)",
                background: "rgba(255, 255, 255, 0.92)",
                color: isWishlisted ? "#e11d48" : "#64748b",
                display: "inline-flex",
                alignItems: "center",
                justifyContent: "center",
                cursor: "pointer",
              }}
            >
              <Heart size={14} fill={isWishlisted ? "currentColor" : "none"} />
            </button>
          </div>
        </div>

        {showImage ? (
          <img
            src={thumbnail}
            alt={product.productName}
            className="ks-product-img"
            loading="lazy"
            onError={() => setFailedThumbnail(thumbnail)}
          />
        ) : (
          <div className="ks-product-placeholder" aria-hidden="true">
            <Package size={36} strokeWidth={1.5} />
            <span>Chưa có ảnh</span>
          </div>
        )}
      </Link>

      <div className="ks-product-body">
        <div className="ks-product-meta-row">
          <Link to={shopPath} className="ks-product-shop-link" title={product.shopName}>
            <Store size={12} aria-hidden="true" />
            <span>{product.shopName}</span>
          </Link>
          <span
            style={{
              fontSize: "11px",
              color: "var(--color-muted)",
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
          >
            {product.categoryName}
          </span>
        </div>

        <Link to={detailPath} className="ks-product-title-link">
          {product.productName}
        </Link>

        <div className="ks-product-stock-note ks-tabular">
          {product.inStock && product.availableQuantity > 0
            ? `Sẵn sàng xuất kho: ${product.availableQuantity} sản phẩm`
            : "Tạm hết hàng tại Kho sàn"}
        </div>

        <div className="ks-product-price-row ks-tabular">
          <span className="ks-product-price">
            {formatPriceRange(product.minPrice, product.maxPrice)}
          </span>
        </div>

        <div className="ks-product-foot">
          <Link
            to={detailPath}
            className={`ew-btn ${
              product.inStock ? "ew-btn--primary" : "ew-btn--secondary"
            } ew-btn--md ew-btn--full`}
          >
            <Eye size={15} aria-hidden="true" />
            <span>{product.inStock ? "Chọn phân loại & Mua" : "Xem chi tiết"}</span>
          </Link>
        </div>
      </div>
    </article>
  );
};
