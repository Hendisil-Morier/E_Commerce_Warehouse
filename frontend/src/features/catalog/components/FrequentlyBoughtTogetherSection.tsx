import React from "react";
import { useQuery } from "@tanstack/react-query";
import { RecommendationShelf } from "@/features/catalog/components/RecommendationShelf";
import { aiService } from "@/services/ai.service";

export interface FrequentlyBoughtTogetherSectionProps {
  productId: number;
  limit?: number;
}

export const FrequentlyBoughtTogetherSection: React.FC<FrequentlyBoughtTogetherSectionProps> = ({
  productId,
  limit = 6,
}) => {
  const { data, isLoading, isError, error, refetch } = useQuery({
    queryKey: ["recommendations", "fbt", productId, limit],
    queryFn: () => aiService.getFrequentlyBoughtTogether(productId, limit),
    enabled: productId > 0,
    staleTime: 5 * 60 * 1000,
    retry: 1,
  });

  return (
    <RecommendationShelf
      title="Thường được mua cùng"
      subtitle="Phân tích đơn hàng mua kèm (Association Rules) & phụ kiện tương thích"
      source="frequently_bought_together"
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
