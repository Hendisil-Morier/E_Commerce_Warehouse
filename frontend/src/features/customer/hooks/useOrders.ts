import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { orderService } from "@/services/order.service";
import type {
  CancelOrderRequest,
  CheckoutRequest,
  CreatePaymentRequest,
  OrderQuery,
} from "@/types/order";

export const ORDER_QUERY_KEYS = {
  all: ["orders"] as const,
  list: (query: OrderQuery) => ["orders", "list", query] as const,
  statusCounts: ["orders", "status-counts"] as const,
  detail: (orderId: number) => ["orders", "detail", orderId] as const,
  tracking: (orderId: number) => ["orders", "tracking", orderId] as const,
};

export function useMyOrders(query: OrderQuery) {
  return useQuery({
    queryKey: ORDER_QUERY_KEYS.list(query),
    queryFn: () => orderService.getMyOrders(query),
  });
}

export function useMyOrderStatusCounts() {
  return useQuery({
    queryKey: ORDER_QUERY_KEYS.statusCounts,
    queryFn: () => orderService.getMyOrderStatusCounts(),
  });
}

export function useMyOrderDetail(orderId: number | null) {
  return useQuery({
    queryKey: ORDER_QUERY_KEYS.detail(orderId ?? 0),
    queryFn: () => orderService.getMyOrderById(orderId!),
    enabled: orderId !== null && Number.isFinite(orderId) && orderId > 0,
    refetchIntervalInBackground: false,
    refetchInterval: (query) => {
      const status = query.state.data?.orderStatus;
      if (!status) return false;
      if (["Delivered", "Completed", "Cancelled", "Expired"].includes(status)) {
        return false;
      }
      return 20_000;
    },
  });
}

export function useMyOrderTracking(orderId: number | null) {
  return useQuery({
    queryKey: ORDER_QUERY_KEYS.tracking(orderId ?? 0),
    queryFn: () => orderService.getMyOrderTracking(orderId!),
    enabled: orderId !== null && Number.isFinite(orderId) && orderId > 0,
    refetchIntervalInBackground: false,
    refetchInterval: (query) => {
      const status = query.state.data?.orderStatus;
      if (!status) return false;
      if (["Delivered", "Completed", "Cancelled", "Expired"].includes(status)) {
        return false;
      }
      return 20_000;
    },
  });
}

export function useCheckoutMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      payload,
      idempotencyKey,
    }: {
      payload: CheckoutRequest;
      idempotencyKey?: string;
    }) => orderService.checkout(payload, idempotencyKey),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["customer", "cart"] });
      void queryClient.invalidateQueries({ queryKey: ORDER_QUERY_KEYS.all });
      void queryClient.invalidateQueries({ queryKey: ["public"] });
    },
  });
}

export function useCancelOrderMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      payload,
    }: {
      orderId: number;
      payload: CancelOrderRequest;
    }) => orderService.cancelMyOrder(orderId, payload),
    onSuccess: (_data, variables) => {
      void queryClient.invalidateQueries({ queryKey: ORDER_QUERY_KEYS.all });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.detail(variables.orderId),
      });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.tracking(variables.orderId),
      });
      void queryClient.invalidateQueries({ queryKey: ["public"] });
    },
  });
}

export function useCancelSellerOrderMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      sellerOrderId,
      payload,
    }: {
      orderId: number;
      sellerOrderId: number;
      payload: CancelOrderRequest;
    }) => orderService.cancelMySellerOrder(orderId, sellerOrderId, payload),
    onSuccess: (_data, variables) => {
      void queryClient.invalidateQueries({ queryKey: ORDER_QUERY_KEYS.all });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.detail(variables.orderId),
      });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.tracking(variables.orderId),
      });
      void queryClient.invalidateQueries({ queryKey: ["public"] });
    },
  });
}

export function useConfirmReceivedMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      sellerOrderId,
    }: {
      orderId: number;
      sellerOrderId: number;
    }) => orderService.confirmReceived(orderId, sellerOrderId),
    onSuccess: (_data, variables) => {
      void queryClient.invalidateQueries({ queryKey: ORDER_QUERY_KEYS.all });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.detail(variables.orderId),
      });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.tracking(variables.orderId),
      });
    },
  });
}

export function usePayOrderMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: ({
      orderId,
      payload,
    }: {
      orderId: number;
      payload: CreatePaymentRequest;
    }) => orderService.payOrder(orderId, payload),
    onSuccess: (_data, variables) => {
      void queryClient.invalidateQueries({ queryKey: ORDER_QUERY_KEYS.all });
      void queryClient.invalidateQueries({
        queryKey: ORDER_QUERY_KEYS.detail(variables.orderId),
      });
    },
  });
}
