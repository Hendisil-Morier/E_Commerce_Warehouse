import axiosClient from "@/lib/axios";
import type { PagedResult } from "@/types/api";

export interface ReviewApiDto {
  reviewId: number;
  customerId: number;
  customerName: string;
  orderItemId: number;
  variantId: number;
  sku: string;
  rating: number;
  comment: string | null;
  isVisible: boolean;
  createdAt: string;
  imageUrls?: string[];
}

export interface ProductReviewsSummaryApiDto {
  averageRating: number;
  totalReviews: number;
  reviews: PagedResult<ReviewApiDto>;
}

export interface AdminReviewApiDto extends ReviewApiDto {
  productId: number;
  productName: string;
  shopName: string;
}

export interface CreateReviewPayload {
  orderItemId: number;
  rating: number;
  comment?: string;
  imageUrls?: string[];
}

export const reviewService = {
  async getProductReviews(
    productId: number,
    params?: { page?: number; pageSize?: number }
  ): Promise<ProductReviewsSummaryApiDto> {
    const res = await axiosClient.get<ProductReviewsSummaryApiDto>(
      `/api/v1/products/${productId}/reviews`,
      { params: { page: 1, pageSize: 10, ...params } }
    );
    return res.data;
  },

  async createReview(payload: CreateReviewPayload): Promise<ReviewApiDto> {
    const res = await axiosClient.post<ReviewApiDto>("/api/v1/reviews", payload);
    return res.data;
  },

  async getAdminReviews(params?: {
    productId?: number;
    rating?: number;
    isVisible?: boolean;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<AdminReviewApiDto>> {
    const res = await axiosClient.get<PagedResult<AdminReviewApiDto>>(
      "/api/v1/admin/reviews",
      { params: { page: 1, pageSize: 20, ...params } }
    );
    return res.data;
  },

  async setVisibility(reviewId: number, isVisible: boolean): Promise<ReviewApiDto> {
    const res = await axiosClient.patch<ReviewApiDto>(
      `/api/v1/admin/reviews/${reviewId}/visibility`,
      { isVisible }
    );
    return res.data;
  },
};
