import axiosClient from "@/lib/axios";
import type { PagedResult } from "@/types/api";

export type SettlementStatus = "Pending" | "Approved" | "Paid" | "Cancelled";

export interface SettlementListItemApiDto {
  settlementId: number;
  sellerId: number;
  sellerBusinessName: string;
  settlementCode: string;
  periodStart: string;
  periodEnd: string;
  grossAmount: number;
  refundDeductionAmount: number;
  commissionRateSnapshot: number;
  commissionAmount: number;
  netPayoutAmount: number;
  status: SettlementStatus;
  paymentReference: string | null;
  createdAt: string;
  approvedAt: string | null;
  paidAt: string | null;
}

export interface SettlementItemApiDto {
  settlementItemId: number;
  sellerOrderId: number;
  orderCode: string;
  grossAmount: number;
  refundAmount: number;
  commissionAmount: number;
  netAmount: number;
}

export interface SettlementDetailApiDto extends SettlementListItemApiDto {
  note: string | null;
  createdBy: number;
  approvedBy: number | null;
  items: SettlementItemApiDto[];
}

export interface SellerFinanceSummaryApiDto {
  commissionRate: number;
  totalDeliveredGross: number;
  unsettledGross: number;
  unsettledEstimatedCommission: number;
  unsettledEstimatedNet: number;
  totalSettledNet: number;
  totalPaidNet: number;
  unsettledOrderCount: number;
}

export interface GenerateSettlementPayload {
  sellerId: number;
  periodStart: string;
  periodEnd: string;
  note?: string;
}

export interface MarkSettlementPaidPayload {
  paymentReference: string;
  note?: string;
}

export const settlementService = {
  // Seller Finance
  async getSellerSummary(): Promise<SellerFinanceSummaryApiDto> {
    const res = await axiosClient.get<SellerFinanceSummaryApiDto>(
      "/api/v1/seller/finance/summary"
    );
    return res.data;
  },

  async getSellerSettlements(params?: {
    status?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<SettlementListItemApiDto>> {
    const res = await axiosClient.get<PagedResult<SettlementListItemApiDto>>(
      "/api/v1/seller/finance/settlements",
      { params: { page: 1, pageSize: 20, ...params } }
    );
    return res.data;
  },

  async getSellerSettlementById(id: number): Promise<SettlementDetailApiDto> {
    const res = await axiosClient.get<SettlementDetailApiDto>(
      `/api/v1/seller/finance/settlements/${id}`
    );
    return res.data;
  },

  // Admin Settlements
  async getAdminSettlements(params?: {
    sellerId?: number;
    status?: string;
    page?: number;
    pageSize?: number;
  }): Promise<PagedResult<SettlementListItemApiDto>> {
    const res = await axiosClient.get<PagedResult<SettlementListItemApiDto>>(
      "/api/v1/admin/settlements",
      { params: { page: 1, pageSize: 20, ...params } }
    );
    return res.data;
  },

  async getAdminSettlementById(id: number): Promise<SettlementDetailApiDto> {
    const res = await axiosClient.get<SettlementDetailApiDto>(
      `/api/v1/admin/settlements/${id}`
    );
    return res.data;
  },

  async generateSettlement(
    payload: GenerateSettlementPayload
  ): Promise<SettlementDetailApiDto> {
    const res = await axiosClient.post<SettlementDetailApiDto>(
      "/api/v1/admin/settlements/generate",
      payload
    );
    return res.data;
  },

  async approveSettlement(id: number): Promise<SettlementDetailApiDto> {
    const res = await axiosClient.post<SettlementDetailApiDto>(
      `/api/v1/admin/settlements/${id}/approve`
    );
    return res.data;
  },

  async markSettlementPaid(
    id: number,
    payload: MarkSettlementPaidPayload
  ): Promise<SettlementDetailApiDto> {
    const res = await axiosClient.post<SettlementDetailApiDto>(
      `/api/v1/admin/settlements/${id}/mark-paid`,
      payload
    );
    return res.data;
  },
};
