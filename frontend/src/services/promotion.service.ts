import axiosClient from "@/lib/axios";

export type VoucherScope = "Platform" | "Shop";
export type DiscountType = "FixedAmount" | "Percentage";

export interface VoucherApiDto {
  voucherId: number;
  code: string;
  title: string;
  scope: VoucherScope;
  shopId: number | null;
  shopName: string | null;
  discountType: DiscountType;
  discountValue: number;
  maxDiscountAmount: number | null;
  minOrderAmount: number;
  usageLimit: number;
  usedCount: number;
  perUserLimit: number;
  startTime: string;
  endTime: string;
  isActive: boolean;
  createdAt: string;
}

export interface CreateVoucherPayload {
  code: string;
  title: string;
  shopId?: number | null;
  discountType: DiscountType;
  discountValue: number;
  maxDiscountAmount?: number | null;
  minOrderAmount: number;
  usageLimit: number;
  perUserLimit: number;
  startTime: string;
  endTime: string;
}

export interface FlashSaleItemApiDto {
  flashSaleItemId: number;
  flashSaleId: number;
  variantId: number;
  productId: number;
  productName: string;
  variantName: string;
  sku: string;
  thumbnailUrl: string | null;
  originalPrice: number;
  salePrice: number;
  quantityLimit: number;
  soldQuantity: number;
  remainingQuantity: number;
  maxPerCustomer: number;
}

export interface FlashSaleApiDto {
  flashSaleId: number;
  title: string;
  description: string | null;
  startTime: string;
  endTime: string;
  isActive: boolean;
  liveStatus: "Upcoming" | "Live" | "Ended";
  items: FlashSaleItemApiDto[];
}

export interface CreateFlashSalePayload {
  title: string;
  description?: string;
  startTime: string;
  endTime: string;
  items: Array<{
    variantId: number;
    salePrice: number;
    quantityLimit: number;
    maxPerCustomer: number;
  }>;
}

export const promotionService = {
  async getAvailableVouchers(params?: { shopId?: number; scope?: VoucherScope }): Promise<VoucherApiDto[]> {
    const res = await axiosClient.get<VoucherApiDto[]>("/api/v1/vouchers/available", { params });
    return res.data;
  },

  async getAdminVouchers(scope?: VoucherScope): Promise<VoucherApiDto[]> {
    const res = await axiosClient.get<VoucherApiDto[]>("/api/v1/admin/vouchers", {
      params: scope ? { scope } : undefined,
    });
    return res.data;
  },

  async createAdminVoucher(payload: CreateVoucherPayload): Promise<VoucherApiDto> {
    const res = await axiosClient.post<VoucherApiDto>("/api/v1/admin/vouchers", payload);
    return res.data;
  },

  async setAdminVoucherStatus(id: number, isActive: boolean): Promise<VoucherApiDto> {
    const res = await axiosClient.patch<VoucherApiDto>(`/api/v1/admin/vouchers/${id}/status`, { isActive });
    return res.data;
  },

  async getSellerVouchers(): Promise<VoucherApiDto[]> {
    const res = await axiosClient.get<VoucherApiDto[]>("/api/v1/seller/vouchers");
    return res.data;
  },

  async createSellerVoucher(payload: CreateVoucherPayload): Promise<VoucherApiDto> {
    const res = await axiosClient.post<VoucherApiDto>("/api/v1/seller/vouchers", payload);
    return res.data;
  },

  async setSellerVoucherStatus(id: number, isActive: boolean): Promise<VoucherApiDto> {
    const res = await axiosClient.patch<VoucherApiDto>(`/api/v1/seller/vouchers/${id}/status`, { isActive });
    return res.data;
  },

  async getActiveFlashSales(): Promise<FlashSaleApiDto[]> {
    const res = await axiosClient.get<FlashSaleApiDto[]>("/api/v1/flash-sales/active");
    return res.data;
  },

  async getAdminFlashSales(): Promise<FlashSaleApiDto[]> {
    const res = await axiosClient.get<FlashSaleApiDto[]>("/api/v1/admin/flash-sales");
    return res.data;
  },

  async createAdminFlashSale(payload: CreateFlashSalePayload): Promise<FlashSaleApiDto> {
    const res = await axiosClient.post<FlashSaleApiDto>("/api/v1/admin/flash-sales", payload);
    return res.data;
  },

  async setAdminFlashSaleStatus(id: number, isActive: boolean): Promise<FlashSaleApiDto> {
    const res = await axiosClient.patch<FlashSaleApiDto>(`/api/v1/admin/flash-sales/${id}/status`, { isActive });
    return res.data;
  },

  async uploadEvidenceImage(file: File): Promise<{ url: string }> {
    const formData = new FormData();
    formData.append("file", file);
    const res = await axiosClient.post<{ url: string }>("/api/v1/customer/uploads/images", formData, {
      headers: { "Content-Type": "multipart/form-data" },
    });
    return res.data;
  },
};
