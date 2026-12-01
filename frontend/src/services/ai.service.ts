import axiosClient from "@/lib/axios";
import type {
  ForYouRecommendationsResponseDto,
  FrequentlyBoughtTogetherResponseDto,
  PersonalizedPromotionsResponseDto,
  PickingRoute2DDto,
  ProductModerationAiResult,
  RecentlyViewedResponseDto,
  RelatedProductItemDto,
  SellerProductAssistRequest,
  SellerProductAssistResponse,
  SmartCartSuggestionsResponseDto,
  StockoutForecastSummaryDto,
  StorefrontChatRequest,
  StorefrontChatResponse,
} from "@/types/ai";
import { getLocalRecentProductIds, getOrCreateSessionId } from "@/utils/behaviorTracker";

const AI_LLM_TIMEOUT_MS = 30000;

function sessionHeaders() {
  return {
    "X-Session-Id": getOrCreateSessionId(),
  };
}

function serializeRecentIds(recentIds?: number[]): string | undefined {
  const list = recentIds ?? getLocalRecentProductIds();
  if (!list.length) return undefined;
  return list.slice(0, 20).join(",");
}

export const aiService = {
  /** Pha 2 (S4): AI viết mô tả & gợi ý biến thể */
  async generateSellerProductAssist(
    payload: SellerProductAssistRequest
  ): Promise<SellerProductAssistResponse> {
    const response = await axiosClient.post<SellerProductAssistResponse>(
      "/api/v1/seller/ai/product-assist",
      payload,
      { timeout: AI_LLM_TIMEOUT_MS }
    );
    return response.data;
  },

  /** Pha 3 (A3): AI kiểm duyệt sản phẩm Hybrid */
  async checkAdminProductModeration(
    productId: number,
    forceAiCheck = false
  ): Promise<ProductModerationAiResult> {
    const response = await axiosClient.post<ProductModerationAiResult>(
      `/api/v1/admin/ai/products/${productId}/moderation-check`,
      { forceAiCheck },
      { timeout: AI_LLM_TIMEOUT_MS }
    );
    return response.data;
  },

  /** Pha 4 (Storefront): Chatbot tư vấn kèm Product Card & Ngữ cảnh cá nhân hóa */
  async sendStorefrontChat(
    payload: StorefrontChatRequest
  ): Promise<StorefrontChatResponse> {
    const recentProductIds = payload.recentProductIds ?? getLocalRecentProductIds();
    const response = await axiosClient.post<StorefrontChatResponse>(
      "/api/v1/ai/chat",
      {
        ...payload,
        sessionId: payload.sessionId ?? getOrCreateSessionId(),
        recentProductIds: recentProductIds.length > 0 ? recentProductIds.slice(0, 10) : undefined,
      },
      {
        timeout: AI_LLM_TIMEOUT_MS,
        headers: sessionHeaders(),
      }
    );
    return response.data;
  },

  /** Pha 5 (Product Detail): Gợi ý sản phẩm liên quan — 0 token */
  async getRelatedProducts(
    productId: number,
    limit = 8
  ): Promise<RelatedProductItemDto[]> {
    const response = await axiosClient.get<RelatedProductItemDto[]>(
      `/api/v1/products/${productId}/related`,
      { params: { limit } }
    );
    return response.data;
  },

  /** Pha 6A (W3): Dự báo hết hàng kho — 0 token */
  async getWarehouseStockoutForecast(params?: {
    warehouseId?: number;
    leadTimeDays?: number;
    targetCoverDays?: number;
  }): Promise<StockoutForecastSummaryDto> {
    const response = await axiosClient.get<StockoutForecastSummaryDto>(
      "/api/v1/warehouse/analytics/stockout-forecast",
      { params }
    );
    return response.data;
  },

  /** Pha 6A (S7): Dự báo hết hàng của Seller — 0 token */
  async getSellerStockoutForecast(params?: {
    leadTimeDays?: number;
    targetCoverDays?: number;
  }): Promise<StockoutForecastSummaryDto> {
    const response = await axiosClient.get<StockoutForecastSummaryDto>(
      "/api/v1/seller/analytics/stockout-forecast",
      { params }
    );
    return response.data;
  },

  /** Pha 6B (W7): Tối ưu lộ trình soạn hàng 2D — 0 token */
  async getPickingRoute2D(issueId: number): Promise<PickingRoute2DDto> {
    const response = await axiosClient.get<PickingRoute2DDto>(
      `/api/v1/warehouse/issues/${issueId}/picking-route`
    );
    return response.data;
  },

  /** AI Cá nhân hóa: Gợi ý dành riêng cho bạn (Hybrid Ranking 0-token + Cold-start fallback) */
  async getForYouRecommendations(
    limit = 12,
    recentProductIds?: number[]
  ): Promise<ForYouRecommendationsResponseDto> {
    const recent = serializeRecentIds(recentProductIds);
    const response = await axiosClient.get<ForYouRecommendationsResponseDto>(
      "/api/v1/recommendations/for-you",
      {
        params: {
          limit,
          ...(recent ? { recentProductIds: recent } : {}),
        },
        headers: sessionHeaders(),
      }
    );
    return response.data;
  },

  /** AI Cá nhân hóa: Sản phẩm bạn vừa xem */
  async getRecentlyViewedProducts(
    limit = 8,
    recentProductIds?: number[]
  ): Promise<RecentlyViewedResponseDto> {
    const recent = serializeRecentIds(recentProductIds);
    const response = await axiosClient.get<RecentlyViewedResponseDto>(
      "/api/v1/recommendations/recently-viewed",
      {
        params: {
          limit,
          ...(recent ? { recentProductIds: recent } : {}),
        },
        headers: sessionHeaders(),
      }
    );
    return response.data;
  },

  /** AI Cá nhân hóa: Sản phẩm thường được mua cùng (Association Rules: Support, Confidence, Lift) */
  async getFrequentlyBoughtTogether(
    productId: number,
    limit = 6
  ): Promise<FrequentlyBoughtTogetherResponseDto> {
    const response = await axiosClient.get<FrequentlyBoughtTogetherResponseDto>(
      `/api/v1/recommendations/products/${productId}/frequently-bought-together`,
      { params: { limit } }
    );
    return response.data;
  },

  /** AI Cá nhân hóa: Smart Cart — Gợi ý phụ kiện & sản phẩm mua kèm theo giỏ hàng hiện tại */
  async getSmartCartSuggestions(limit = 8): Promise<SmartCartSuggestionsResponseDto> {
    const response = await axiosClient.get<SmartCartSuggestionsResponseDto>(
      "/api/v1/recommendations/cart-suggestions",
      {
        params: { limit },
        headers: sessionHeaders(),
      }
    );
    return response.data;
  },

  /** AI Cá nhân hóa: Ưu đãi Flash Sale & Voucher xếp hạng theo sở thích */
  async getPersonalizedPromotions(
    limit = 8,
    recentProductIds?: number[]
  ): Promise<PersonalizedPromotionsResponseDto> {
    const recent = serializeRecentIds(recentProductIds);
    const response = await axiosClient.get<PersonalizedPromotionsResponseDto>(
      "/api/v1/recommendations/promotions",
      {
        params: {
          limit,
          ...(recent ? { recentProductIds: recent } : {}),
        },
        headers: sessionHeaders(),
      }
    );
    return response.data;
  },
};
