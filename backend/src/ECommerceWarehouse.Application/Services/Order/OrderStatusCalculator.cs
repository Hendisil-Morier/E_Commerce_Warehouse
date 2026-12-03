using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;

namespace ECommerceWarehouse.Application.Services;

internal static class OrderStatusCalculator
{
    /// <summary>
    /// Tính lại trạng thái tổng hợp của đơn tổng (Orders) từ tập các đơn con (SellerOrders) và thanh toán.
    /// </summary>
    public static string ComputeAggregateOrderStatus(Order order)
    {
        if (order.OrderStatus == OrderStatuses.Expired)
        {
            return OrderStatuses.Expired;
        }

        if (order.SellerOrders.Count == 0)
        {
            return order.OrderStatus;
        }

        if (order.SellerOrders.All(so => so.Status == SellerOrderStatuses.Cancelled))
        {
            return OrderStatuses.Cancelled;
        }

        var isPaidOrCod = order.Payments.Any(p =>
            p.PaymentMethod == PaymentMethods.COD ||
            p.PaymentStatus == PaymentStatuses.Paid ||
            p.PaymentStatus == PaymentStatuses.PartiallyRefunded ||
            p.PaymentStatus == PaymentStatuses.Refunded);

        if (order.OrderStatus == OrderStatuses.PendingPayment && !isPaidOrCod)
        {
            return OrderStatuses.PendingPayment;
        }

        var active = order.SellerOrders
            .Where(so => so.Status != SellerOrderStatuses.Cancelled)
            .ToList();

        if (active.All(so =>
                so.Status == SellerOrderStatuses.Delivered ||
                so.Status == SellerOrderStatuses.Completed ||
                so.Status == SellerOrderStatuses.Returned))
        {
            return OrderStatuses.Completed;
        }

        if (active.All(so =>
                so.Status == SellerOrderStatuses.Shipped ||
                so.Status == SellerOrderStatuses.Delivered ||
                so.Status == SellerOrderStatuses.Completed ||
                so.Status == SellerOrderStatuses.Returned))
        {
            return OrderStatuses.Shipped;
        }

        if (active.Any(so =>
                so.Status == SellerOrderStatuses.Shipped ||
                so.Status == SellerOrderStatuses.Delivered ||
                so.Status == SellerOrderStatuses.Completed ||
                so.Status == SellerOrderStatuses.Returned))
        {
            return OrderStatuses.PartiallyShipped;
        }

        if (active.Any(so =>
                so.Status == SellerOrderStatuses.Confirmed ||
                so.Status == SellerOrderStatuses.Preparing ||
                so.Status == SellerOrderStatuses.ReadyToShip))
        {
            return OrderStatuses.Processing;
        }

        return isPaidOrCod ? OrderStatuses.Confirmed : OrderStatuses.PendingPayment;
    }
}

public static class OrderTabClassifier
{
    public const string TabPendingPayment = "PendingPayment";
    public const string TabPending = "Pending";
    public const string TabPreparing = "Preparing";
    public const string TabShipping = "Shipping";
    public const string TabDelivered = "Delivered";
    public const string TabCancelled = "Cancelled";
    public const string TabReturns = "Returns";

    public static string ClassifyCustomerOrder(
        string orderStatus,
        IReadOnlyCollection<string> sellerOrderStatuses,
        bool hasReturnRequest)
    {
        if (hasReturnRequest || sellerOrderStatuses.Any(s => s == SellerOrderStatuses.Returned))
        {
            return TabReturns;
        }

        if (orderStatus == OrderStatuses.Cancelled || orderStatus == OrderStatuses.Expired)
        {
            return TabCancelled;
        }

        if (orderStatus == OrderStatuses.PendingPayment)
        {
            return TabPendingPayment;
        }

        if (sellerOrderStatuses.Any(s => s == SellerOrderStatuses.Shipped || s == SellerOrderStatuses.DeliveryFailed))
        {
            return TabShipping;
        }

        var active = sellerOrderStatuses.Where(s => s != SellerOrderStatuses.Cancelled).ToList();
        if (active.Count > 0 && active.All(s => s == SellerOrderStatuses.Delivered || s == SellerOrderStatuses.Completed))
        {
            return TabDelivered;
        }

        if (active.Any(s =>
                s == SellerOrderStatuses.Confirmed ||
                s == SellerOrderStatuses.Preparing ||
                s == SellerOrderStatuses.ReadyToShip))
        {
            return TabPreparing;
        }

        return TabPending;
    }

    public static string ClassifySellerOrder(string sellerOrderStatus, bool hasReturnRequest)
    {
        if (hasReturnRequest || sellerOrderStatus == SellerOrderStatuses.Returned)
        {
            return TabReturns;
        }

        return sellerOrderStatus switch
        {
            SellerOrderStatuses.Pending => TabPending,
            SellerOrderStatuses.Confirmed or SellerOrderStatuses.Preparing or SellerOrderStatuses.ReadyToShip => TabPreparing,
            SellerOrderStatuses.Shipped or SellerOrderStatuses.DeliveryFailed => TabShipping,
            SellerOrderStatuses.Delivered or SellerOrderStatuses.Completed => TabDelivered,
            SellerOrderStatuses.Cancelled => TabCancelled,
            _ => TabPending
        };
    }
}
