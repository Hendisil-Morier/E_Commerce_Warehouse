import React, { useState } from "react";
import { Package, Store } from "lucide-react";
import { Link } from "react-router-dom";
import type { ChatProductCardDto } from "@/types/ai";
import { trackRecommendationClick } from "@/utils/behaviorTracker";
import { formatPriceRange } from "@/utils/catalogHelpers";
import { resolveAssetUrl } from "@/utils/formatters";

export interface ChatProductCardProps {
  product: ChatProductCardDto;
  onNavigate?: () => void;
}

export const ChatProductCard: React.FC<ChatProductCardProps> = ({
  product,
  onNavigate,
}) => {
  const imgUrl = resolveAssetUrl(product.primaryImageUrl);
  const [failedImgUrl, setFailedImgUrl] = useState<string | null>(null);
  const showImage = Boolean(imgUrl) && failedImgUrl !== imgUrl;

  return (
    <Link
      to={`/products/${product.productId}`}
      onClick={() => {
        trackRecommendationClick(product.productId, "chatbot");
        onNavigate?.();
      }}
      style={{
        display: "flex",
        gap: "10px",
        padding: "8px",
        borderRadius: "10px",
        border: "1px solid #e2e8f0",
        background: "#ffffff",
        textDecoration: "none",
        color: "inherit",
        transition: "border-color 0.15s ease, box-shadow 0.15s ease",
      }}
    >
      <div
        style={{
          width: "56px",
          height: "56px",
          borderRadius: "8px",
          overflow: "hidden",
          flexShrink: 0,
          background: "#f1f5f9",
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
        }}
      >
        {showImage ? (
          <img
            src={imgUrl}
            alt={product.productName}
            style={{ width: "100%", height: "100%", objectFit: "cover" }}
            loading="lazy"
            onError={() => setFailedImgUrl(imgUrl)}
          />
        ) : (
          <Package size={20} color="#94a3b8" />
        )}
      </div>

      <div style={{ flex: 1, minWidth: 0, display: "flex", flexDirection: "column", gap: "3px" }}>
        <div
          style={{
            fontSize: "0.84rem",
            fontWeight: 600,
            color: "#0f172a",
            overflow: "hidden",
            textOverflow: "ellipsis",
            display: "-webkit-box",
            WebkitLineClamp: 2,
            WebkitBoxOrient: "vertical",
            lineHeight: 1.3,
          }}
        >
          {product.productName}
        </div>

        <div
          style={{
            fontSize: "0.83rem",
            fontWeight: 700,
            color: "#059669",
          }}
        >
          {formatPriceRange(product.minPrice, product.maxPrice)}
        </div>

        {product.matchReason && (
          <div
            style={{
              fontSize: "0.71rem",
              fontWeight: 600,
              color: "#047857",
              background: "#ecfdf5",
              borderRadius: "6px",
              padding: "2px 6px",
              alignSelf: "flex-start",
              maxWidth: "100%",
              overflow: "hidden",
              textOverflow: "ellipsis",
              whiteSpace: "nowrap",
            }}
            title={product.matchReason}
          >
            {product.matchReason}
          </div>
        )}

        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            gap: "6px",
            fontSize: "0.74rem",
          }}
        >
          <span
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: "4px",
              color: "#64748b",
              overflow: "hidden",
              textOverflow: "ellipsis",
              whiteSpace: "nowrap",
            }}
          >
            <Store size={11} />
            {product.shopName}
          </span>
          <span
            style={{
              flexShrink: 0,
              padding: "1px 6px",
              borderRadius: "999px",
              fontWeight: 600,
              background: product.inStock ? "#dcfce7" : "#fee2e2",
              color: product.inStock ? "#166534" : "#991b1b",
            }}
          >
            {product.inStock ? `Còn ${product.availableQuantity}` : "Hết hàng"}
          </span>
        </div>
      </div>
    </Link>
  );
};
