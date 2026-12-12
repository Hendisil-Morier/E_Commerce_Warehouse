import { API_ENDPOINTS } from "@/constants/endpoints";
import axiosClient from "@/lib/axios";
import type { OrderShipmentDto } from "@/types/order";

export const shipmentService = {
  async failShipment(
    shipmentId: number,
    reason: string
  ): Promise<OrderShipmentDto> {
    const response = await axiosClient.post<OrderShipmentDto>(
      API_ENDPOINTS.SHIPMENTS.FAIL(shipmentId),
      { reason }
    );
    return response.data;
  },

  async redeliverShipment(shipmentId: number): Promise<OrderShipmentDto> {
    const response = await axiosClient.post<OrderShipmentDto>(
      API_ENDPOINTS.SHIPMENTS.REDELIVER(shipmentId)
    );
    return response.data;
  },

  async returnShipment(
    shipmentId: number,
    reason?: string
  ): Promise<OrderShipmentDto> {
    const response = await axiosClient.post<OrderShipmentDto>(
      API_ENDPOINTS.SHIPMENTS.RETURN(shipmentId),
      reason ? { reason } : {}
    );
    return response.data;
  },
};
