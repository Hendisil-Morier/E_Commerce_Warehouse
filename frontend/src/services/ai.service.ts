import axiosClient from "@/lib/axios";
import type {
  PickingRoute2DDto,
  ProductModerationAiResult,
  RelatedProductItemDto,
  SellerProductAssistRequest,
  SellerProductAssistResponse,
  StockoutForecastSummaryDto,
  StorefrontChatRequest,
  StorefrontChatResponse,
} from "@/types/ai";

const AI_LLM_TIMEOUT_MS = 30000;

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

  /** Pha 4 (Storefront): Chatbot tư vấn kèm Product Card */
  async sendStorefrontChat(
    payload: StorefrontChatRequest
  ): Promise<StorefrontChatResponse> {
    const response = await axiosClient.post<StorefrontChatResponse>(
      "/api/v1/ai/chat",
      payload,
      { timeout: AI_LLM_TIMEOUT_MS }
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
};
