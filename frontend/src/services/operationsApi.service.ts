import axiosClient from "@/lib/axios";
import type { PagedResult } from "@/types/api";
import type { OrderDetailDto, OrderItemDto, OrderListItemDto, OrderStatusHistoryDto } from "@/types/order";
import type { PaymentMethod, RefundStatus, SellerOrderStatus } from "@/types/operations";
import type { ReturnRequestApiDto } from "@/services/warehouse.service";

// ============================================
// Seller & Admin Real Backend API DTOs
// ============================================

export interface SellerOrderListItemApiDto {
  sellerOrderId: number;
  orderId: number;
  orderCode: string;
  customerName: string;
  warehouseId: number | null;
  warehouseName: string | null;
  subtotal: number;
  status: SellerOrderStatus;
  orderStatus: string;
  paymentMethod: PaymentMethod;
  paymentStatus: string;
  itemCount: number;
  createdAt: string;
}

export interface SellerOrderDetailApiDto {
  sellerOrderId: number;
  orderId: number;
  orderCode: string;
  sellerId: number;
  warehouseId: number | null;
  warehouseName: string | null;
  subtotal: number;
  status: SellerOrderStatus;
  orderStatus: string;
  cancelReason: string | null;
  cancelledAt: string | null;
  recipientName: string;
  recipientPhone: string;
  shippingProvince: string;
  shippingDistrict: string;
  shippingWard: string;
  shippingStreetAddress: string;
  paymentMethod: PaymentMethod;
  paymentStatus: string;
  createdAt: string;
  updatedAt: string | null;
  items: OrderItemDto[];
  statusHistories: OrderStatusHistoryDto[];
}

export interface SellerOrderStatusCountsApiDto {
  total: number;
  pending: number;
  preparing: number;
  shipping: number;
  delivered: number;
  cancelled: number;
  returns: number;
}

export interface SellerDashboardApiDto {
  totalProducts: number;
  approvedProducts: number;
  pendingProducts: number;
  totalOrders: number;
  pendingOrders: number;
  completedOrders: number;
  totalRevenue: number;
  openReturns: number;
  lowStockVariantCount: number;
}

export interface AdminDashboardApiDto {
  totalUsers: number;
  totalSellers: number;
  pendingSellers: number;
  totalProducts: number;
  pendingProducts: number;
  totalOrders: number;
  activeOrders: number;
  totalRevenue: number;
  pendingRefunds: number;
  pendingRefundAmount: number;
}

export interface RefundApiDto {
  refundId: number;
  paymentId: number;
  orderId: number;
  orderCode: string;
  sellerOrderId: number | null;
  returnRequestId: number | null;
  returnRequestCode: string | null;
  paymentAmount: number;
  totalRefundedOnPayment: number;
  amount: number;
  reason: string | null;
  refundStatus: RefundStatus;
  approvedBy: number | null;
  processedAt: string | null;
  createdAt: string;
}

export const operationsApiService = {
  // Seller Orders & Dashboard
  async getSellerOrders(params?: {
    status?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<SellerOrderListItemApiDto>> {
    const res = await axiosClient.get<PagedResult<SellerOrderListItemApiDto>>(
      "/api/v1/seller/orders",
      { params: { page: 1, pageSize: 100, ...params } }
    );
    return res.data;
  },

  async getSellerOrderStatusCounts(): Promise<SellerOrderStatusCountsApiDto> {
    const res = await axiosClient.get<SellerOrderStatusCountsApiDto>(
      "/api/v1/seller/orders/status-counts"
    );
    return res.data;
  },

  async getSellerOrderById(sellerOrderId: number): Promise<SellerOrderDetailApiDto> {
    const res = await axiosClient.get<SellerOrderDetailApiDto>(
      `/api/v1/seller/orders/${sellerOrderId}`
    );
    return res.data;
  },

  async confirmSellerOrder(sellerOrderId: number): Promise<SellerOrderDetailApiDto> {
    const res = await axiosClient.post<SellerOrderDetailApiDto>(
      `/api/v1/seller/orders/${sellerOrderId}/confirm`
    );
    return res.data;
  },

  async cancelSellerOrder(
    sellerOrderId: number,
    reason: string
  ): Promise<SellerOrderDetailApiDto> {
    const res = await axiosClient.post<SellerOrderDetailApiDto>(
      `/api/v1/seller/orders/${sellerOrderId}/cancel`,
      { reason }
    );
    return res.data;
  },

  async getSellerDashboard(): Promise<SellerDashboardApiDto> {
    const res = await axiosClient.get<SellerDashboardApiDto>("/api/v1/seller/dashboard");
    return res.data;
  },

  // Returns Approve / Reject (Seller & Admin)
  async getReturns(params?: {
    status?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<ReturnRequestApiDto>> {
    const res = await axiosClient.get<PagedResult<ReturnRequestApiDto>>("/api/v1/returns", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async approveReturn(returnRequestId: number): Promise<ReturnRequestApiDto> {
    const res = await axiosClient.post<ReturnRequestApiDto>(
      `/api/v1/returns/${returnRequestId}/approve`
    );
    return res.data;
  },

  async rejectReturn(returnRequestId: number, reason: string): Promise<ReturnRequestApiDto> {
    const res = await axiosClient.post<ReturnRequestApiDto>(
      `/api/v1/returns/${returnRequestId}/reject`,
      { reason }
    );
    return res.data;
  },

  // Admin Orders
  async getAdminOrders(params?: {
    status?: string;
    search?: string;
    from?: string;
    to?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<OrderListItemDto>> {
    const res = await axiosClient.get<PagedResult<OrderListItemDto>>("/api/v1/admin/orders", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async getAdminOrderById(orderId: number): Promise<OrderDetailDto> {
    const res = await axiosClient.get<OrderDetailDto>(`/api/v1/admin/orders/${orderId}`);
    return res.data;
  },

  // Admin Refunds
  async getAdminRefunds(params?: {
    status?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<RefundApiDto>> {
    const res = await axiosClient.get<PagedResult<RefundApiDto>>("/api/v1/admin/refunds", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async approveRefund(refundId: number): Promise<RefundApiDto> {
    const res = await axiosClient.post<RefundApiDto>(`/api/v1/admin/refunds/${refundId}/approve`);
    return res.data;
  },

  async rejectRefund(refundId: number, reason: string): Promise<RefundApiDto> {
    const res = await axiosClient.post<RefundApiDto>(`/api/v1/admin/refunds/${refundId}/reject`, {
      reason,
    });
    return res.data;
  },

  async completeRefund(refundId: number): Promise<RefundApiDto> {
    const res = await axiosClient.post<RefundApiDto>(`/api/v1/admin/refunds/${refundId}/complete`);
    return res.data;
  },

  // Admin Dashboard
  async getAdminDashboard(): Promise<AdminDashboardApiDto> {
    const res = await axiosClient.get<AdminDashboardApiDto>("/api/v1/admin/dashboard");
    return res.data;
  },
};
