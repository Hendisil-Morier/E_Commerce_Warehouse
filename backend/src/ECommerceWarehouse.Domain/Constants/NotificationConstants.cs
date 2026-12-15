namespace ECommerceWarehouse.Domain.Constants;

public static class NotificationTypes
{
    // Khách hàng
    public const string OrderConfirmed = "ORDER_CONFIRMED";
    public const string OrderPreparing = "ORDER_PREPARING";
    public const string OrderShipped = "ORDER_SHIPPED";
    public const string OrderInTransit = "ORDER_IN_TRANSIT";
    public const string OrderDelivered = "ORDER_DELIVERED";
    public const string OrderDeliveryFailed = "ORDER_DELIVERY_FAILED";
    public const string OrderCancelled = "ORDER_CANCELLED";
    public const string OrderExpired = "ORDER_EXPIRED";
    public const string ReturnUpdated = "RETURN_UPDATED";
    public const string RefundUpdated = "REFUND_UPDATED";
    public const string SellerApplicationUpdated = "SELLER_APPLICATION_UPDATED";

    // Seller
    public const string SellerNewOrder = "SELLER_NEW_ORDER";
    public const string SellerOrderCancelled = "SELLER_ORDER_CANCELLED";
    public const string SellerOrderCompleted = "SELLER_ORDER_COMPLETED";
    public const string SellerReturnRequested = "SELLER_RETURN_REQUESTED";
    public const string SellerProductApproved = "SELLER_PRODUCT_APPROVED";
    public const string SellerProductRejected = "SELLER_PRODUCT_REJECTED";
    public const string SellerSettlementUpdated = "SELLER_SETTLEMENT_UPDATED";
    public const string SellerReceiptConfirmed = "SELLER_RECEIPT_CONFIRMED";
    public const string SellerNewReview = "SELLER_NEW_REVIEW";

    // Warehouse
    public const string WarehouseIssueToPick = "WAREHOUSE_ISSUE_TO_PICK";
    public const string WarehouseIssueCancelled = "WAREHOUSE_ISSUE_CANCELLED";
    public const string WarehouseReturnToInspect = "WAREHOUSE_RETURN_TO_INSPECT";
    public const string WarehouseReceiptPending = "WAREHOUSE_RECEIPT_PENDING";
    public const string WarehouseTransferPending = "WAREHOUSE_TRANSFER_PENDING";
    public const string WarehouseStockCountPending = "WAREHOUSE_STOCK_COUNT_PENDING";

    // Admin
    public const string AdminSellerPending = "ADMIN_SELLER_PENDING";
    public const string AdminProductPending = "ADMIN_PRODUCT_PENDING";
    public const string AdminRefundPending = "ADMIN_REFUND_PENDING";
    public const string AdminReturnRequested = "ADMIN_RETURN_REQUESTED";
    public const string AdminReviewFlagged = "ADMIN_REVIEW_FLAGGED";

    public static readonly IReadOnlySet<string> CustomerEmailMilestones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        OrderConfirmed,
        OrderShipped,
        OrderDelivered,
        OrderDeliveryFailed,
        OrderCancelled
    };
}
