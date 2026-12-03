import axiosClient from "@/lib/axios";

export interface WishlistItemApiDto {
  wishlistItemId: number;
  productId: number;
  productName: string;
  minPrice: number | null;
  thumbnailUrl: string | null;
  addedAt: string;
}

export interface WishlistApiDto {
  wishlistId: number;
  wishlistName: string;
  items: WishlistItemApiDto[];
}

export const wishlistService = {
  async getMyWishlist(): Promise<WishlistApiDto> {
    const res = await axiosClient.get<WishlistApiDto>("/api/v1/wishlist");
    return res.data;
  },

  async addItem(productId: number): Promise<WishlistApiDto> {
    const res = await axiosClient.post<WishlistApiDto>("/api/v1/wishlist/items", {
      productId,
    });
    return res.data;
  },

  async removeItem(productId: number): Promise<WishlistApiDto> {
    const res = await axiosClient.delete<WishlistApiDto>(
      `/api/v1/wishlist/items/${productId}`
    );
    return res.data;
  },
};
