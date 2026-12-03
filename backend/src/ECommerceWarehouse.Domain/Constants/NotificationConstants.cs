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
    public const string ReturnUpdated = "RETURN_UPDATED";

    // Seller
    public const string SellerNewOrder = "SELLER_NEW_ORDER";
    public const string SellerOrderCancelled = "SELLER_ORDER_CANCELLED";
    public const string SellerReturnRequested = "SELLER_RETURN_REQUESTED";
    public const string SellerProductApproved = "SELLER_PRODUCT_APPROVED";
    public const string SellerProductRejected = "SELLER_PRODUCT_REJECTED";

    // Warehouse
    public const string WarehouseIssueToPick = "WAREHOUSE_ISSUE_TO_PICK";
    public const string WarehouseReturnToInspect = "WAREHOUSE_RETURN_TO_INSPECT";

    // Admin
    public const string AdminSellerPending = "ADMIN_SELLER_PENDING";
    public const string AdminProductPending = "ADMIN_PRODUCT_PENDING";

    public static readonly IReadOnlySet<string> CustomerEmailMilestones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        OrderConfirmed,
        OrderShipped,
        OrderDelivered,
        OrderDeliveryFailed,
        OrderCancelled
    };
}
