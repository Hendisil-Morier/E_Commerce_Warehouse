using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Shipping;

namespace ECommerceWarehouse.Application.DTOs.Order;

public class CheckoutRequestDto
{
    public long AddressId { get; set; }
    public string PaymentMethod { get; set; } = "COD";
    public string? Note { get; set; }
    /// <summary>
    /// Nếu truyền danh sách CartItemIds thì chỉ đặt các dòng đó; nếu null/rỗng thì đặt toàn bộ giỏ hàng.
    /// </summary>
    public List<long>? CartItemIds { get; set; }
    public string? PlatformVoucherCode { get; set; }
    public Dictionary<long, string>? ShopVoucherCodes { get; set; }
}

public class CancelOrderRequestDto
{
    public string Reason { get; set; } = null!;
}

public class OrderQueryDto : PaginationQuery
{
    public string? Status { get; set; }
    public string? Search { get; set; }
    public string? Q { get; set; }
}

public class OrderStatusCountsDto
{
    public int Total { get; set; }
    public int PendingPayment { get; set; }
    public int Pending { get; set; }
    public int Preparing { get; set; }
    public int Shipping { get; set; }
    public int Delivered { get; set; }
    public int Cancelled { get; set; }
    public int Returns { get; set; }
}

public class AdminOrderQueryDto : PaginationQuery
{
    public string? Status { get; set; }
    public string? Search { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public class OrderItemDto
{
    public long OrderItemId { get; set; }
    public long VariantId { get; set; }
    public string ProductName { get; set; } = null!;
    public string SKU { get; set; } = null!;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
}

public class TrackingWarehouseDto
{
    public string? Name { get; set; }
    public string? Address { get; set; }
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
}

public class TrackingPointDto
{
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
}

public class TrackingEstimatedPositionDto
{
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
    public double Progress { get; set; }
}

public class OrderShipmentDto
{
    public long ShipmentId { get; set; }
    public string? CarrierCode { get; set; }
    public string? CarrierName { get; set; }
    public string? TrackingNumber { get; set; }
    public string ShippingStatus { get; set; } = null!;
    public decimal CodAmount { get; set; }
    public int DeliveryAttempts { get; set; }
    public string? FailedReason { get; set; }
    public DateTime? ShippedAt { get; set; }
    public DateTime? EstimatedDeliveryAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<ShipmentTrackingEventDto> TrackingEvents { get; set; } = new();
}

public class OrderSellerOrderDto
{
    public long SellerOrderId { get; set; }
    public long SellerId { get; set; }
    public string SellerBusinessName { get; set; } = null!;
    public long? WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public string? WarehouseAddress { get; set; }
    public TrackingWarehouseDto? Warehouse { get; set; }
    public TrackingPointDto? Destination { get; set; }
    public TrackingEstimatedPositionDto? EstimatedPosition { get; set; }
    public DateTime? EstimatedDeliveryAt { get; set; }
    public bool IsEstimated { get; set; } = true;
    public decimal Subtotal { get; set; }
    public string Status { get; set; } = null!;
    public string? CancelReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public OrderShipmentDto? Shipment { get; set; }
    public List<OrderItemDto> Items { get; set; } = new();
}

public class OrderStatusHistoryDto
{
    public long HistoryId { get; set; }
    public long? SellerOrderId { get; set; }
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = null!;
    public string? Reason { get; set; }
    public long? ChangedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class OrderListItemDto
{
    public long OrderId { get; set; }
    public string OrderCode { get; set; } = null!;
    public decimal Subtotal { get; set; }
    public decimal ShippingFee { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string OrderStatus { get; set; } = null!;
    public string PaymentMethod { get; set; } = null!;
    public string PaymentStatus { get; set; } = null!;
    public DateTime? ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int SellerOrderCount { get; set; }
    public int TotalItemCount { get; set; }
}

public class OrderDetailDto
{
    public long OrderId { get; set; }
    public string OrderCode { get; set; } = null!;
    public string? IdempotencyKey { get; set; }
    public string RecipientName { get; set; } = null!;
    public string RecipientPhone { get; set; } = null!;
    public string ShippingProvince { get; set; } = null!;
    public string ShippingDistrict { get; set; } = null!;
    public string ShippingWard { get; set; } = null!;
    public string ShippingStreetAddress { get; set; } = null!;
    public decimal? ShippingLatitude { get; set; }
    public decimal? ShippingLongitude { get; set; }
    public decimal Subtotal { get; set; }
    public decimal ShippingFee { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string OrderStatus { get; set; } = null!;
    public DateTime? ExpiresAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public List<OrderSellerOrderDto> SellerOrders { get; set; } = new();
    public List<PaymentDto> Payments { get; set; } = new();
    public List<OrderStatusHistoryDto> StatusHistories { get; set; } = new();
}

public class OrderTrackingStepDto
{
    public string Key { get; set; } = null!;
    public string Label { get; set; } = null!;
    public bool IsCompleted { get; set; }
    public bool IsCurrent { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class MergedTrackingEventDto
{
    public string Source { get; set; } = null!;
    public string? Code { get; set; }
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public string? LocationName { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public DateTime EventTime { get; set; }
    public long? ActorUserId { get; set; }
}

public class OrderTrackingPackageDto
{
    public long SellerOrderId { get; set; }
    public long SellerId { get; set; }
    public string SellerBusinessName { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string? CarrierCode { get; set; }
    public string? CarrierName { get; set; }
    public string? TrackingNumber { get; set; }
    public string? ShippingStatus { get; set; }
    public DateTime? ShippedAt { get; set; }
    public DateTime? EstimatedDeliveryAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public int DeliveryAttempts { get; set; }
    public string? FailedReason { get; set; }
    public TrackingWarehouseDto? Warehouse { get; set; }
    public TrackingPointDto? Destination { get; set; }
    public TrackingEstimatedPositionDto? EstimatedPosition { get; set; }
    public bool IsEstimated { get; set; } = true;
    public string CurrentStepKey { get; set; } = null!;
    public int CurrentStepIndex { get; set; }
    public List<OrderTrackingStepDto> Steps { get; set; } = new();
    public List<OrderItemDto> Items { get; set; } = new();
    public List<MergedTrackingEventDto> Timeline { get; set; } = new();
}

public class OrderTrackingDto
{
    public long OrderId { get; set; }
    public string OrderCode { get; set; } = null!;
    public string OrderStatus { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public List<OrderTrackingPackageDto> Packages { get; set; } = new();
}
