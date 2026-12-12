export type PaymentMethod = "COD" | "BankTransfer" | "EWallet" | "CreditCard";

export interface OrderPagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface CheckoutRequest {
  addressId: number;
  paymentMethod: PaymentMethod;
  note?: string | null;
  cartItemIds?: number[] | null;
  platformVoucherCode?: string | null;
  shopVoucherCodes?: Record<number, string> | null;
}

export interface CancelOrderRequest {
  reason: string;
}

export interface CreatePaymentRequest {
  paymentMethod: PaymentMethod;
}

export interface OrderQuery {
  status?: string;
  search?: string;
  q?: string;
  page?: number;
  pageSize?: number;
}

export interface OrderStatusCountsDto {
  total: number;
  pendingPayment: number;
  pending: number;
  preparing: number;
  shipping: number;
  delivered: number;
  cancelled: number;
  returns: number;
}

export interface SellerOrderStatusCountsDto {
  total: number;
  pending: number;
  preparing: number;
  shipping: number;
  delivered: number;
  cancelled: number;
  returns: number;
}
export interface OrderItemDto {
  orderItemId: number;
  variantId: number;
  productName: string;
  sku: string;
  unitPrice: number;
  quantity: number;
  lineTotal: number;
}

export interface ShipmentTrackingEventDto {
  eventId: number;
  shipmentId: number;
  milestone: string;
  title: string;
  description: string | null;
  locationName: string | null;
  latitude: number | null;
  longitude: number | null;
  eventTime: string;
}

export interface TrackingWarehouseDto {
  name: string | null;
  address: string | null;
  lat: number | null;
  lng: number | null;
}

export interface TrackingPointDto {
  lat: number | null;
  lng: number | null;
}

export interface TrackingEstimatedPositionDto {
  lat: number | null;
  lng: number | null;
  progress: number;
}

export interface OrderShipmentDto {
  shipmentId: number;
  carrierCode: string | null;
  carrierName: string | null;
  trackingNumber: string | null;
  shippingStatus: string;
  codAmount: number;
  deliveryAttempts?: number;
  failedReason: string | null;
  shippedAt: string | null;
  estimatedDeliveryAt: string | null;
  deliveredAt: string | null;
  createdAt: string;
  trackingEvents: ShipmentTrackingEventDto[];
}

export interface OrderSellerOrderDto {
  sellerOrderId: number;
  sellerId: number;
  sellerBusinessName: string;
  warehouseId: number | null;
  warehouseName: string | null;
  warehouseAddress: string | null;
  warehouse: TrackingWarehouseDto | null;
  destination: TrackingPointDto | null;
  estimatedPosition: TrackingEstimatedPositionDto | null;
  estimatedDeliveryAt: string | null;
  isEstimated: boolean;
  subtotal: number;
  status: string;
  cancelReason: string | null;
  cancelledAt: string | null;
  shipment: OrderShipmentDto | null;
  items: OrderItemDto[];
}

export interface PaymentDto {
  paymentId: number;
  orderId: number;
  paymentMethod: string;
  amount: number;
  paymentStatus: string;
  transactionCode: string | null;
  paidAt: string | null;
  createdAt: string;
}

export interface OrderStatusHistoryDto {
  historyId: number;
  sellerOrderId: number | null;
  fromStatus: string | null;
  toStatus: string;
  reason: string | null;
  changedBy: number | null;
  createdAt: string;
}

export interface OrderListItemDto {
  orderId: number;
  orderCode: string;
  subtotal: number;
  shippingFee: number;
  discountAmount: number;
  totalAmount: number;
  orderStatus: string;
  paymentMethod: string;
  paymentStatus: string;
  expiresAt: string | null;
  createdAt: string;
  sellerOrderCount: number;
  totalItemCount: number;
}

export interface OrderDetailDto {
  orderId: number;
  orderCode: string;
  idempotencyKey: string | null;
  recipientName: string;
  recipientPhone: string;
  shippingProvince: string;
  shippingDistrict: string;
  shippingWard: string;
  shippingStreetAddress: string;
  shippingLatitude?: number | null;
  shippingLongitude?: number | null;
  subtotal: number;
  shippingFee: number;
  discountAmount: number;
  totalAmount: number;
  orderStatus: string;
  expiresAt: string | null;
  cancelReason: string | null;
  cancelledAt: string | null;
  note: string | null;
  createdAt: string;
  updatedAt: string | null;
  sellerOrders: OrderSellerOrderDto[];
  payments: PaymentDto[];
  statusHistories: OrderStatusHistoryDto[];
}

export interface OrderTrackingStepDto {
  key: string;
  label: string;
  isCompleted: boolean;
  isCurrent: boolean;
  completedAt: string | null;
}

export interface MergedTrackingEventDto {
  source: string;
  code: string | null;
  title: string;
  description: string | null;
  locationName: string | null;
  latitude: number | null;
  longitude: number | null;
  eventTime: string;
  actorUserId: number | null;
}

export interface OrderTrackingPackageDto {
  sellerOrderId: number;
  sellerId: number;
  sellerBusinessName: string;
  status: string;
  carrierCode: string | null;
  carrierName: string | null;
  trackingNumber: string | null;
  shippingStatus: string | null;
  shippedAt: string | null;
  estimatedDeliveryAt: string | null;
  deliveredAt: string | null;
  deliveryAttempts: number;
  failedReason: string | null;
  warehouse: TrackingWarehouseDto | null;
  destination: TrackingPointDto | null;
  estimatedPosition: TrackingEstimatedPositionDto | null;
  isEstimated: boolean;
  currentStepKey: string;
  currentStepIndex: number;
  steps: OrderTrackingStepDto[];
  items: OrderItemDto[];
  timeline: MergedTrackingEventDto[];
}

export interface OrderTrackingDto {
  orderId: number;
  orderCode: string;
  orderStatus: string;
  createdAt: string;
  packages: OrderTrackingPackageDto[];
}
