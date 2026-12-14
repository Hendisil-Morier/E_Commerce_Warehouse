import { API_ENDPOINTS } from "@/constants/endpoints";
import axiosClient from "@/lib/axios";
import type { PagedResult } from "@/types/api";
import type {
  CancelOrderRequest,
  CheckoutRequest,
  CreatePaymentRequest,
  OrderDetailDto,
  OrderListItemDto,
  OrderPagedResult,
  OrderQuery,
  OrderStatusCountsDto,
  OrderTrackingDto,
  PaymentDto,
} from "@/types/order";

export interface ShippingQuoteApiDto {
  sellerId: number;
  sellerBusinessName: string;
  warehouseId: number;
  warehouseName: string;
  warehouseProvince: string | null;
  zoneType: string;
  zoneName: string;
  distanceKm: number;
  totalWeightGrams: number;
  subtotal: number;
  shippingFee: number;
  isFreeShip: boolean;
  estimatedDaysMin: number;
  estimatedDaysMax: number;
}

export interface CheckoutPreviewRequestPayload {
  addressId: number;
  cartItemIds?: number[];
  platformVoucherCode?: string;
  shopVoucherCodes?: Record<number, string>;
}

export interface CheckoutPreviewResponseDto {
  subtotal: number;
  totalShippingFee: number;
  platformDiscountAmount: number;
  shopDiscountAmount: number;
  totalDiscountAmount: number;
  totalAmount: number;
  sellerQuotes: ShippingQuoteApiDto[];
}

export const orderService = {
  async previewCheckout(
    payload: CheckoutPreviewRequestPayload
  ): Promise<CheckoutPreviewResponseDto> {
    const response = await axiosClient.post<CheckoutPreviewResponseDto>(
      "/api/v1/orders/checkout-preview",
      payload
    );
    return response.data;
  },
  async checkout(
    payload: CheckoutRequest,
    idempotencyKey?: string
  ): Promise<OrderDetailDto> {
    const response = await axiosClient.post<OrderDetailDto>(
      API_ENDPOINTS.ORDERS.BASE,
      payload,
      idempotencyKey
        ? { headers: { "Idempotency-Key": idempotencyKey } }
        : undefined
    );
    return response.data;
  },

  async getMyOrders(query: OrderQuery): Promise<OrderPagedResult<OrderListItemDto>> {
    const cleanParams = Object.fromEntries(
      Object.entries(query).filter(
        ([, v]) => v !== undefined && v !== null && v !== ""
      )
    );
    const response = await axiosClient.get<OrderPagedResult<OrderListItemDto>>(
      API_ENDPOINTS.ORDERS.BASE,
      { params: cleanParams }
    );
    return response.data;
  },

  async getMyOrderStatusCounts(): Promise<OrderStatusCountsDto> {
    const response = await axiosClient.get<OrderStatusCountsDto>(
      API_ENDPOINTS.ORDERS.STATUS_COUNTS
    );
    return response.data;
  },

  async getMyOrderById(orderId: number): Promise<OrderDetailDto> {
    const response = await axiosClient.get<OrderDetailDto>(
      API_ENDPOINTS.ORDERS.BY_ID(orderId)
    );
    return response.data;
  },

  async getMyOrderTracking(orderId: number): Promise<OrderTrackingDto> {
    const response = await axiosClient.get<OrderTrackingDto>(
      API_ENDPOINTS.ORDERS.TRACKING(orderId)
    );
    return response.data;
  },

  async cancelMyOrder(
    orderId: number,
    payload: CancelOrderRequest
  ): Promise<OrderDetailDto> {
    const response = await axiosClient.post<OrderDetailDto>(
      API_ENDPOINTS.ORDERS.CANCEL(orderId),
      payload
    );
    return response.data;
  },

  async cancelMySellerOrder(
    orderId: number,
    sellerOrderId: number,
    payload: CancelOrderRequest
  ): Promise<OrderDetailDto> {
    const response = await axiosClient.post<OrderDetailDto>(
      API_ENDPOINTS.ORDERS.CANCEL_SELLER_ORDER(orderId, sellerOrderId),
      payload
    );
    return response.data;
  },

  async confirmReceived(
    orderId: number,
    sellerOrderId: number
  ): Promise<OrderDetailDto> {
    const response = await axiosClient.post<OrderDetailDto>(
      API_ENDPOINTS.ORDERS.CONFIRM_RECEIVED(orderId, sellerOrderId)
    );
    return response.data;
  },

  async payOrder(
    orderId: number,
    payload: CreatePaymentRequest
  ): Promise<PaymentDto> {
    const response = await axiosClient.post<PaymentDto>(
      API_ENDPOINTS.ORDERS.PAYMENTS(orderId),
      payload
    );
    return response.data;
  },

  async createVnPayUrl(orderId: number): Promise<{
    orderId: number;
    orderCode: string;
    amount: number;
    paymentUrl: string;
  }> {
    const response = await axiosClient.post<{
      orderId: number;
      orderCode: string;
      amount: number;
      paymentUrl: string;
    }>(`/api/v1/payments/vnpay/create-url/${orderId}`);
    return response.data;
  },

  async getSePayQr(orderId: number): Promise<SePayQrInfoDto> {
    const response = await axiosClient.get<SePayQrInfoDto>(
      `/api/v1/payments/sepay/qr/${orderId}`
    );
    return response.data;
  },

  async getMyReturns(): Promise<PagedResult<CustomerReturnRequestDto>> {
    const response = await axiosClient.get<PagedResult<CustomerReturnRequestDto>>(
      "/api/v1/returns",
      { params: { page: 1, pageSize: 100 } }
    );
    return response.data;
  },

  async createReturnRequest(
    sellerOrderId: number,
    payload: {
      reason: string;
      items: Array<{ orderItemId: number; quantity: number }>;
      imageUrls?: string[];
    }
  ): Promise<CustomerReturnRequestDto> {
    const response = await axiosClient.post<CustomerReturnRequestDto>(
      `/api/v1/seller-orders/${sellerOrderId}/returns`,
      payload
    );
    return response.data;
  },

  async cancelReturnRequest(returnRequestId: number): Promise<CustomerReturnRequestDto> {
    const response = await axiosClient.post<CustomerReturnRequestDto>(
      `/api/v1/returns/${returnRequestId}/cancel`
    );
    return response.data;
  },
};

export interface CustomerReturnRequestDto {
  returnRequestId: number;
  requestCode: string;
  sellerOrderId: number;
  orderId: number;
  orderCode: string;
  reason: string;
  status: string;
  rejectReason: string | null;
  createdAt: string;
  items: Array<{
    returnItemId: number;
    orderItemId: number;
    productName: string;
    sku: string;
    quantity: number;
  }>;
}

export interface SePayQrInfoDto {
  orderId: number;
  orderCode: string;
  amount: number;
  bankCode: string;
  accountNumber: string;
  accountName: string;
  transferContent: string;
  qrImageUrl: string;
  paymentStatus: string;
  orderStatus: string;
  isPaid: boolean;
  expiresAt?: string | null;
}
