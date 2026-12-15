import axiosClient from "@/lib/axios";
import type { PagedResult } from "@/types/api";
import type {
  InspectionResult,
  IssueStatus,
  IssueType,
  ReceiptStatus,
  ReceiptType,
  ReturnStatus,
  ShippingStatus,
  StockMovementType,
  StorageType,
} from "@/types/operations";

// ============================================
// Warehouse & WMS Real Backend API DTOs
// ============================================

export interface WarehouseApiDto {
  warehouseId: number;
  warehouseName: string;
  warehouseType: "Platform" | "Seller";
  ownerSellerId: number | null;
  ownerSellerName: string | null;
  address: string;
  province?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  isActive: boolean;
  locationCount: number;
  createdAt: string;
  updatedAt: string | null;
}

export interface WarehouseLocationApiDto {
  locationId: number;
  warehouseId: number;
  locationCode: string;
  storageType: StorageType;
  isSellable: boolean;
  isActive: boolean;
}

export interface InventoryItemApiDto {
  inventoryId: number;
  warehouseId: number;
  warehouseName: string;
  locationId: number;
  locationCode: string;
  storageType: StorageType;
  isSellable: boolean;
  variantId: number;
  productId: number;
  productName: string;
  variantName: string;
  sku: string;
  sellerId: number;
  shopName: string;
  quantityOnHand: number;
  quantityReserved: number;
  availableQuantity: number;
  updatedAt: string;
}

export interface StockMovementApiDto {
  stockMovementId: number;
  warehouseId: number;
  locationId: number;
  locationCode: string;
  variantId: number;
  sku: string;
  productName: string;
  variantName: string;
  movementType: StockMovementType;
  onHandChange: number;
  reservedChange: number;
  onHandAfter: number;
  reservedAfter: number;
  referenceType: string;
  referenceId: number;
  createdBy: number | null;
  createdByName: string | null;
  createdAt: string;
  note: string | null;
}

export interface ReceiptDetailApiDto {
  receiptDetailId: number;
  variantId: number;
  sku: string;
  productName: string;
  variantName: string;
  locationId: number;
  locationCode: string;
  quantity: number;
  unitCost: number | null;
}

export interface ReceiptApiDto {
  receiptId: number;
  receiptCode: string;
  warehouseId: number;
  warehouseName: string;
  receiptType: ReceiptType;
  status: ReceiptStatus;
  senderSellerId: number | null;
  senderSellerName: string | null;
  note: string | null;
  createdBy: number;
  createdByName: string | null;
  confirmedBy: number | null;
  confirmedByName: string | null;
  createdAt: string;
  confirmedAt: string | null;
  totalLines: number;
  totalQuantity: number;
  details: ReceiptDetailApiDto[];
}

export interface ReceiptCatalogVariantOptionApiDto {
  variantId: number;
  productId: number;
  sku: string;
  barcode: string | null;
  productName: string;
  variantName: string;
  productStatus: string;
  sellerId: number;
  sellerBusinessName: string;
  shopName: string;
  availableQuantity: number;
}

export interface IssueDetailApiDto {
  issueDetailId: number;
  variantId: number;
  sku: string;
  barcode: string | null;
  productName: string;
  variantName: string;
  locationId: number;
  locationCode: string;
  quantity: number;
  pickedQuantity: number;
  reservationId: number | null;
  isFullyPicked: boolean;
}

export interface IssueApiDto {
  issueId: number;
  issueCode: string;
  warehouseId: number;
  warehouseName: string;
  sellerOrderId: number | null;
  orderCode: string | null;
  issueType: IssueType;
  status: IssueStatus;
  note: string | null;
  createdBy: number;
  createdByName: string | null;
  approvedBy: number | null;
  approvedByName: string | null;
  dispatchedBy: number | null;
  dispatchedByName: string | null;
  createdAt: string;
  approvedAt: string | null;
  dispatchedAt: string | null;
  totalQuantity: number;
  totalPickedQuantity: number;
  details: IssueDetailApiDto[];
}

export interface CarrierApiDto {
  carrierId: number;
  carrierCode: string;
  carrierName: string;
  isActive: boolean;
}

export interface ShipmentTrackingEventApiDto {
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

export interface ShipmentApiDto {
  shipmentId: number;
  sellerOrderId: number;
  orderId: number;
  orderCode: string;
  carrierId: number | null;
  carrierCode: string | null;
  carrierName: string | null;
  trackingNumber: string | null;
  shippingStatus: ShippingStatus;
  codAmount: number;
  deliveryAttempts?: number;
  failedReason: string | null;
  shippedAt: string | null;
  deliveredAt: string | null;
  createdAt: string;
  updatedAt: string | null;
  trackingEvents: ShipmentTrackingEventApiDto[];
}

export interface ReturnItemApiDto {
  returnItemId: number;
  orderItemId: number;
  variantId: number;
  productName: string;
  sku: string;
  unitPrice: number;
  quantity: number;
  inspectionResult: InspectionResult;
  inspectionNote: string | null;
  inspectedBy: number | null;
  inspectedAt: string | null;
  restockLocationId: number | null;
  restockLocationCode: string | null;
}

export interface ReturnRequestApiDto {
  returnRequestId: number;
  requestCode: string;
  sellerOrderId: number;
  orderId: number;
  orderCode: string;
  customerId: number;
  customerName: string;
  sellerId: number;
  reason: string;
  status: ReturnStatus;
  reviewedBy: number | null;
  reviewedAt: string | null;
  rejectReason: string | null;
  createdAt: string;
  updatedAt: string | null;
  items: ReturnItemApiDto[];
}

export interface LowStockAlertApiDto {
  warehouseId: number;
  warehouseName: string;
  locationId: number;
  locationCode: string;
  variantId: number;
  sku: string;
  productName: string;
  quantityOnHand: number;
  quantityReserved: number;
  availableQuantity: number;
}

export interface WarehouseDashboardApiDto {
  totalWarehouses: number;
  totalLocations: number;
  draftReceipts: number;
  pendingIssues: number;
  pendingStockCounts: number;
  inTransitTransfers: number;
  lowStockItems: LowStockAlertApiDto[];
}

export interface CreateReceiptPayload {
  warehouseId: number;
  receiptType: ReceiptType;
  senderSellerId?: number | null;
  note?: string | null;
  details: Array<{
    variantId: number;
    locationId: number;
    quantity: number;
    unitCost?: number | null;
  }>;
}

export const warehouseService = {
  // Dashboard
  async getDashboard(): Promise<WarehouseDashboardApiDto> {
    const res = await axiosClient.get<WarehouseDashboardApiDto>("/api/v1/warehouse/dashboard");
    return res.data;
  },

  // Warehouses & Locations
  async getWarehouses(params?: {
    search?: string;
    warehouseType?: string;
    isActive?: boolean;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<WarehouseApiDto>> {
    const res = await axiosClient.get<PagedResult<WarehouseApiDto>>("/api/v1/warehouses", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async createWarehouse(payload: {
    warehouseName: string;
    warehouseType?: "Platform" | "Seller";
    address: string;
    province?: string;
  }): Promise<WarehouseApiDto> {
    const res = await axiosClient.post<WarehouseApiDto>("/api/v1/warehouses", {
      warehouseType: "Platform",
      ...payload,
    });
    return res.data;
  },

  async updateWarehouse(
    warehouseId: number,
    payload: { warehouseName: string; address: string; province?: string }
  ): Promise<WarehouseApiDto> {
    const res = await axiosClient.put<WarehouseApiDto>(
      `/api/v1/warehouses/${warehouseId}`,
      payload
    );
    return res.data;
  },

  async updateWarehouseStatus(warehouseId: number, isActive: boolean): Promise<WarehouseApiDto> {
    const res = await axiosClient.patch<WarehouseApiDto>(
      `/api/v1/warehouses/${warehouseId}/status`,
      { isActive }
    );
    return res.data;
  },

  async getLocations(warehouseId: number): Promise<WarehouseLocationApiDto[]> {
    const res = await axiosClient.get<WarehouseLocationApiDto[]>(
      `/api/v1/warehouses/${warehouseId}/locations`
    );
    return res.data;
  },

  async createLocation(
    warehouseId: number,
    payload: {
      locationCode: string;
      storageType: StorageType;
      isSellable: boolean;
    }
  ): Promise<WarehouseLocationApiDto> {
    const res = await axiosClient.post<WarehouseLocationApiDto>(
      `/api/v1/warehouses/${warehouseId}/locations`,
      payload
    );
    return res.data;
  },

  async setLocationStatus(locationId: number, isActive: boolean): Promise<WarehouseLocationApiDto> {
    const res = await axiosClient.patch<WarehouseLocationApiDto>(
      `/api/v1/warehouses/locations/${locationId}/status`,
      { isActive }
    );
    return res.data;
  },

  // Inventory & Stock Movements
  async getInventory(params?: {
    warehouseId?: number;
    locationId?: number;
    variantId?: number;
    sellerId?: number;
    search?: string;
    lowStockOnly?: boolean;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<InventoryItemApiDto>> {
    const res = await axiosClient.get<PagedResult<InventoryItemApiDto>>("/api/v1/inventory", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async getStockMovements(params?: {
    warehouseId?: number;
    locationId?: number;
    variantId?: number;
    movementType?: string;
    from?: string;
    to?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<StockMovementApiDto>> {
    const res = await axiosClient.get<PagedResult<StockMovementApiDto>>("/api/v1/stock-movements", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  // Receipts
  async getReceipts(params?: {
    warehouseId?: number;
    status?: string;
    receiptType?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<ReceiptApiDto>> {
    const res = await axiosClient.get<PagedResult<ReceiptApiDto>>("/api/v1/receipts", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async getReceiptById(receiptId: number): Promise<ReceiptApiDto> {
    const res = await axiosClient.get<ReceiptApiDto>(`/api/v1/receipts/${receiptId}`);
    return res.data;
  },

  async getReceiptCatalogOptions(params?: {
    search?: string;
    sellerId?: number;
  }): Promise<ReceiptCatalogVariantOptionApiDto[]> {
    const res = await axiosClient.get<ReceiptCatalogVariantOptionApiDto[]>(
      "/api/v1/receipts/catalog-options",
      { params }
    );
    return res.data;
  },

  async createReceipt(payload: CreateReceiptPayload): Promise<ReceiptApiDto> {
    const res = await axiosClient.post<ReceiptApiDto>("/api/v1/receipts", payload);
    return res.data;
  },

  async confirmReceipt(receiptId: number): Promise<ReceiptApiDto> {
    const res = await axiosClient.post<ReceiptApiDto>(`/api/v1/receipts/${receiptId}/confirm`);
    return res.data;
  },

  async cancelReceipt(receiptId: number): Promise<ReceiptApiDto> {
    const res = await axiosClient.post<ReceiptApiDto>(`/api/v1/receipts/${receiptId}/cancel`);
    return res.data;
  },

  // Issues
  async getIssues(params?: {
    status?: string;
    warehouseId?: number;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<IssueApiDto>> {
    const res = await axiosClient.get<PagedResult<IssueApiDto>>("/api/v1/issues", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async getIssueById(issueId: number): Promise<IssueApiDto> {
    const res = await axiosClient.get<IssueApiDto>(`/api/v1/issues/${issueId}`);
    return res.data;
  },

  async createManualIssue(payload: {
    warehouseId: number;
    issueType: "Adjustment" | "Disposal" | "ReturnToSeller";
    note: string;
    details: Array<{
      locationId: number;
      variantId: number;
      quantity: number;
    }>;
  }): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>("/api/v1/issues", payload);
    return res.data;
  },

  async approveIssue(issueId: number): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>(`/api/v1/issues/${issueId}/approve`);
    return res.data;
  },

  async startPickingIssue(issueId: number): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>(`/api/v1/issues/${issueId}/start-picking`);
    return res.data;
  },

  async scanIssueLine(
    issueId: number,
    lineId: number,
    payload: { code: string; quantity?: number }
  ): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>(
      `/api/v1/issues/${issueId}/lines/${lineId}/scan`,
      { code: payload.code, quantity: payload.quantity ?? 1 }
    );
    return res.data;
  },

  async packIssue(issueId: number): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>(`/api/v1/issues/${issueId}/pack`);
    return res.data;
  },

  async dispatchIssue(issueId: number): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>(`/api/v1/issues/${issueId}/dispatch`);
    return res.data;
  },

  async cancelIssue(issueId: number, reason: string): Promise<IssueApiDto> {
    const res = await axiosClient.post<IssueApiDto>(`/api/v1/issues/${issueId}/cancel`, { reason });
    return res.data;
  },

  // Carriers & Shipments
  async getCarriers(): Promise<CarrierApiDto[]> {
    const res = await axiosClient.get<CarrierApiDto[]>("/api/v1/carriers");
    return res.data;
  },

  async getShipments(params?: {
    status?: string;
    carrierId?: number;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<ShipmentApiDto>> {
    const res = await axiosClient.get<PagedResult<ShipmentApiDto>>("/api/v1/shipments", {
      params: { page: 1, pageSize: 100, ...params },
    });
    return res.data;
  },

  async createShipment(
    sellerOrderId: number,
    payload: { carrierId: number; trackingNumber: string; codAmount?: number }
  ): Promise<ShipmentApiDto> {
    const res = await axiosClient.post<ShipmentApiDto>(
      `/api/v1/seller-orders/${sellerOrderId}/shipments`,
      payload
    );
    return res.data;
  },

  async updateShipmentStatus(
    shipmentId: number,
    payload: { status: ShippingStatus; failedReason?: string | null }
  ): Promise<ShipmentApiDto> {
    const res = await axiosClient.patch<ShipmentApiDto>(
      `/api/v1/shipments/${shipmentId}/status`,
      payload
    );
    return res.data;
  },

  async failShipment(shipmentId: number, reason: string): Promise<ShipmentApiDto> {
    const res = await axiosClient.post<ShipmentApiDto>(
      `/api/v1/shipments/${shipmentId}/fail`,
      { reason }
    );
    return res.data;
  },

  async redeliverShipment(shipmentId: number): Promise<ShipmentApiDto> {
    const res = await axiosClient.post<ShipmentApiDto>(
      `/api/v1/shipments/${shipmentId}/redeliver`
    );
    return res.data;
  },

  async returnShipment(shipmentId: number, reason?: string): Promise<ShipmentApiDto> {
    const res = await axiosClient.post<ShipmentApiDto>(
      `/api/v1/shipments/${shipmentId}/return`,
      reason ? { reason } : {}
    );
    return res.data;
  },

  // Returns (Warehouse side)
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

  async receiveReturn(returnRequestId: number, returnLocationId?: number): Promise<ReturnRequestApiDto> {
    const res = await axiosClient.post<ReturnRequestApiDto>(
      `/api/v1/returns/${returnRequestId}/receive`,
      returnLocationId ? { returnLocationId } : {}
    );
    return res.data;
  },

  async inspectReturnItem(
    returnRequestId: number,
    returnItemId: number,
    payload: {
      inspectionResult: Exclude<InspectionResult, "Pending">;
      restockLocationId: number;
      inspectionNote?: string | null;
    }
  ): Promise<ReturnRequestApiDto> {
    const res = await axiosClient.post<ReturnRequestApiDto>(
      `/api/v1/returns/${returnRequestId}/items/${returnItemId}/inspect`,
      payload
    );
    return res.data;
  },

  // Admin Carriers CRUD
  async getAdminCarriers(): Promise<CarrierApiDto[]> {
    const res = await axiosClient.get<CarrierApiDto[]>("/api/v1/admin/carriers");
    return res.data;
  },

  async createAdminCarrier(payload: {
    carrierCode: string;
    carrierName: string;
    isActive: boolean;
  }): Promise<CarrierApiDto> {
    const res = await axiosClient.post<CarrierApiDto>("/api/v1/admin/carriers", payload);
    return res.data;
  },

  async updateAdminCarrier(
    carrierId: number,
    payload: { carrierCode: string; carrierName: string; isActive: boolean }
  ): Promise<CarrierApiDto> {
    const res = await axiosClient.put<CarrierApiDto>(
      `/api/v1/admin/carriers/${carrierId}`,
      payload
    );
    return res.data;
  },

  async updateAdminCarrierStatus(carrierId: number, isActive: boolean): Promise<CarrierApiDto> {
    const res = await axiosClient.patch<CarrierApiDto>(
      `/api/v1/admin/carriers/${carrierId}/status`,
      { isActive }
    );
    return res.data;
  },

  // Admin Shipping Rates
  async getAdminShippingRates(): Promise<ShippingRateApiDto[]> {
    const res = await axiosClient.get<ShippingRateApiDto[]>("/api/v1/admin/shipping-rates");
    return res.data;
  },

  async updateAdminShippingRate(
    id: number,
    payload: {
      zoneName: string;
      baseFee: number;
      baseWeightGrams: number;
      extraFeePerKg: number;
      freeShipThreshold: number | null;
      estimatedDaysMin: number;
      estimatedDaysMax: number;
      isActive: boolean;
    }
  ): Promise<ShippingRateApiDto> {
    const res = await axiosClient.put<ShippingRateApiDto>(
      `/api/v1/admin/shipping-rates/${id}`,
      payload
    );
    return res.data;
  },

  // Stock Transfers
  async getStockTransfers(params?: {
    sourceWarehouseId?: number;
    destinationWarehouseId?: number;
    status?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<StockTransferListItemApiDto>> {
    const res = await axiosClient.get<PagedResult<StockTransferListItemApiDto>>(
      "/api/v1/warehouse/stock-transfers",
      { params: { page: 1, pageSize: 50, ...params } }
    );
    return res.data;
  },

  async getStockTransferById(id: number): Promise<StockTransferDetailApiDto> {
    const res = await axiosClient.get<StockTransferDetailApiDto>(
      `/api/v1/warehouse/stock-transfers/${id}`
    );
    return res.data;
  },

  async createStockTransfer(payload: {
    sourceWarehouseId: number;
    destinationWarehouseId: number;
    note?: string;
    items: Array<{
      variantId: number;
      sourceLocationId: number;
      destinationLocationId: number;
      quantity: number;
    }>;
  }): Promise<StockTransferDetailApiDto> {
    const res = await axiosClient.post<StockTransferDetailApiDto>(
      "/api/v1/warehouse/stock-transfers",
      payload
    );
    return res.data;
  },

  async approveStockTransfer(id: number): Promise<StockTransferDetailApiDto> {
    const res = await axiosClient.post<StockTransferDetailApiDto>(
      `/api/v1/warehouse/stock-transfers/${id}/approve`
    );
    return res.data;
  },

  async dispatchStockTransfer(id: number): Promise<StockTransferDetailApiDto> {
    const res = await axiosClient.post<StockTransferDetailApiDto>(
      `/api/v1/warehouse/stock-transfers/${id}/dispatch`
    );
    return res.data;
  },

  async receiveStockTransfer(
    id: number,
    payload: {
      items: Array<{
        transferDetailId: number;
        destinationLocationId?: number;
        receivedQuantity: number;
      }>;
    }
  ): Promise<StockTransferDetailApiDto> {
    const res = await axiosClient.post<StockTransferDetailApiDto>(
      `/api/v1/warehouse/stock-transfers/${id}/receive`,
      payload
    );
    return res.data;
  },

  async cancelStockTransfer(id: number): Promise<StockTransferDetailApiDto> {
    const res = await axiosClient.post<StockTransferDetailApiDto>(
      `/api/v1/warehouse/stock-transfers/${id}/cancel`
    );
    return res.data;
  },

  // Stock Counts
  async getStockCounts(params?: {
    warehouseId?: number;
    status?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<StockCountListItemApiDto>> {
    const res = await axiosClient.get<PagedResult<StockCountListItemApiDto>>(
      "/api/v1/warehouse/stock-counts",
      { params: { page: 1, pageSize: 50, ...params } }
    );
    return res.data;
  },

  async getStockCountById(id: number): Promise<StockCountDetailApiDto> {
    const res = await axiosClient.get<StockCountDetailApiDto>(
      `/api/v1/warehouse/stock-counts/${id}`
    );
    return res.data;
  },

  async createStockCount(payload: {
    warehouseId: number;
    note?: string;
    items: Array<{ locationId: number; variantId: number }>;
  }): Promise<StockCountDetailApiDto> {
    const res = await axiosClient.post<StockCountDetailApiDto>(
      "/api/v1/warehouse/stock-counts",
      payload
    );
    return res.data;
  },

  async recordStockCount(
    id: number,
    payload: {
      submitForApproval: boolean;
      items: Array<{
        stockCountDetailId: number;
        countedQuantity: number;
        reason?: string;
      }>;
    }
  ): Promise<StockCountDetailApiDto> {
    const res = await axiosClient.post<StockCountDetailApiDto>(
      `/api/v1/warehouse/stock-counts/${id}/record`,
      payload
    );
    return res.data;
  },

  async approveStockCount(id: number): Promise<StockCountDetailApiDto> {
    const res = await axiosClient.post<StockCountDetailApiDto>(
      `/api/v1/warehouse/stock-counts/${id}/approve`
    );
    return res.data;
  },

  async cancelStockCount(id: number): Promise<StockCountDetailApiDto> {
    const res = await axiosClient.post<StockCountDetailApiDto>(
      `/api/v1/warehouse/stock-counts/${id}/cancel`
    );
    return res.data;
  },
};

export interface ShippingRateApiDto {
  shippingRateId: number;
  zoneType: string;
  zoneName: string;
  baseFee: number;
  baseWeightGrams: number;
  extraFeePerKg: number;
  freeShipThreshold: number | null;
  estimatedDaysMin: number;
  estimatedDaysMax: number;
  isActive: boolean;
  updatedAt: string | null;
}

export interface StockTransferListItemApiDto {
  transferId: number;
  sourceWarehouseId: number;
  sourceWarehouseName: string;
  destinationWarehouseId: number;
  destinationWarehouseName: string;
  transferCode: string;
  status: "Draft" | "Approved" | "InTransit" | "Received" | "Cancelled";
  note: string | null;
  totalQuantity: number;
  createdAt: string;
  approvedAt: string | null;
  shippedAt: string | null;
  receivedAt: string | null;
}

export interface StockTransferLineApiDto {
  transferDetailId: number;
  variantId: number;
  sku: string;
  productName: string;
  sourceLocationId: number;
  sourceLocationCode: string;
  destinationLocationId: number | null;
  destinationLocationCode: string | null;
  quantity: number;
  receivedQuantity: number | null;
}

export interface StockTransferDetailApiDto extends StockTransferListItemApiDto {
  createdBy: number;
  approvedBy: number | null;
  receivedBy: number | null;
  details: StockTransferLineApiDto[];
}

export interface StockCountListItemApiDto {
  stockCountId: number;
  warehouseId: number;
  warehouseName: string;
  countCode: string;
  status: "Draft" | "Counting" | "PendingApproval" | "Approved" | "Cancelled";
  note: string | null;
  itemCount: number;
  createdAt: string;
  approvedAt: string | null;
}

export interface StockCountLineApiDto {
  stockCountDetailId: number;
  locationId: number;
  locationCode: string;
  variantId: number;
  sku: string;
  productName: string;
  systemQuantity: number;
  countedQuantity: number | null;
  difference: number | null;
  reason: string | null;
}

export interface StockCountDetailApiDto extends StockCountListItemApiDto {
  createdBy: number;
  approvedBy: number | null;
  details: StockCountLineApiDto[];
}
