import React from "react";
import { useQuery } from "@tanstack/react-query";
import { RecommendationShelf } from "@/features/catalog/components/RecommendationShelf";
import { aiService } from "@/services/ai.service";

export interface SmartCartSuggestionsSectionProps {
  cartSignature: string;
  limit?: number;
}

export const SmartCartSuggestionsSection: React.FC<SmartCartSuggestionsSectionProps> = ({
  cartSignature,
  limit = 8,
}) => {
  const { data, isLoading, isError, error, refetch } = useQuery({
    queryKey: ["recommendations", "smart-cart", cartSignature, limit],
    queryFn: () => aiService.getSmartCartSuggestions(limit),
    enabled: cartSignature.length > 0,
    staleTime: 2 * 60 * 1000,
    retry: 1,
  });

  return (
    <RecommendationShelf
      title="Gợi ý bổ sung thông minh cho giỏ hàng"
      subtitle="Phụ kiện tương thích và sản phẩm thường được mua kèm với các món trong giỏ của bạn"
      source="smart_cart"
      items={data?.items ?? []}
      isLoading={isLoading}
      isError={isError}
      error={error}
      onRetry={() => void refetch()}
      hideWhenEmpty
      skeletonCount={4}
      showConfidenceBadge
    />
  );
};
