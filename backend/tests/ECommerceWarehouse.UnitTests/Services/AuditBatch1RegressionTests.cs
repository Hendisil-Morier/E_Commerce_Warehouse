using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Catalog;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Application.Validators.Shipping;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace ECommerceWarehouse.UnitTests.Services;

public class AuditBatch1RegressionTests
{
    [Theory]
    [InlineData("Pending")]
    [InlineData("Preparing")]
    [InlineData("Shipping")]
    [InlineData("Delivered")]
    [InlineData("Returns")]
    [InlineData("PendingPayment")]
    [InlineData("Cancelled")]
    public void OrderQueryValidator_AcceptsAllCustomerTabFilters(string tabStatus)
    {
        var validator = new OrderQueryValidator();
        var result = validator.Validate(new OrderQueryDto { Status = tabStatus });
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.ErrorMessage)));
    }

    [Theory]
    [InlineData("Shipping")]
    [InlineData("Returns")]
    [InlineData("Pending")]
    [InlineData("Preparing")]
    [InlineData("Delivered")]
    [InlineData("Cancelled")]
    public void SellerOrderQueryValidator_AcceptsAllSellerTabFilters(string tabStatus)
    {
        var validator = new SellerOrderQueryValidator();
        var result = validator.Validate(new SellerOrderQueryDto { Status = tabStatus });
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.ErrorMessage)));
    }

    [Fact]
    public void CreateStockTransferRequestValidator_SameSourceAndDestinationWarehouse_FailsValidation()
    {
        var validator = new CreateStockTransferRequestValidator();
        var result = validator.Validate(new CreateStockTransferRequestDto
        {
            SourceWarehouseId = 5,
            DestinationWarehouseId = 5,
            Items = [new CreateStockTransferItemDto { VariantId = 1, SourceLocationId = 10, DestinationLocationId = 11, Quantity = 2 }]
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateStockTransferRequestDto.DestinationWarehouseId));
    }

    [Fact]
    public void ReceiveStockTransferRequestValidator_AllowsZeroReceivedQuantity()
    {
        var validator = new ReceiveStockTransferRequestValidator();
        var result = validator.Validate(new ReceiveStockTransferRequestDto
        {
            Items = [new ReceiveStockTransferItemDto { TransferDetailId = 1, ReceivedQuantity = 0 }]
        });

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreateReceiptRequestValidator_RejectsMissingReferenceIdsAndDuplicateLines()
    {
        var validator = new CreateReceiptRequestValidator();

        var missingTransfer = validator.Validate(new CreateReceiptRequestDto
        {
            WarehouseId = 1,
            ReceiptType = ReceiptTypes.TransferInbound,
            Details = [new CreateReceiptDetailItemDto { VariantId = 1, LocationId = 10, Quantity = 5 }]
        });
        Assert.False(missingTransfer.IsValid);

        var missingReturn = validator.Validate(new CreateReceiptRequestDto
        {
            WarehouseId = 1,
            ReceiptType = ReceiptTypes.CustomerReturn,
            Details = [new CreateReceiptDetailItemDto { VariantId = 1, LocationId = 10, Quantity = 5 }]
        });
        Assert.False(missingReturn.IsValid);

        var duplicateLines = validator.Validate(new CreateReceiptRequestDto
        {
            WarehouseId = 1,
            ReceiptType = ReceiptTypes.Adjustment,
            Details =
            [
                new CreateReceiptDetailItemDto { VariantId = 1, LocationId = 10, Quantity = 2 },
                new CreateReceiptDetailItemDto { VariantId = 1, LocationId = 10, Quantity = 3 }
            ]
        });
        Assert.False(duplicateLines.IsValid);
    }

    [Fact]
    public async Task GlobalExceptionMiddleware_ForwardsRetryAfterExtensionAndHeader()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        var middleware = new GlobalExceptionMiddleware(
            _ => throw new BusinessException(
                ErrorCodes.OtpResendTooSoon,
                "Vui lòng chờ trước khi gửi lại OTP.",
                429,
                extensions: new Dictionary<string, object?> { ["retryAfterSeconds"] = 42 }),
            NullLogger<GlobalExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal(429, context.Response.StatusCode);
        Assert.Equal("42", context.Response.Headers.RetryAfter.ToString());

        context.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(42, doc.RootElement.GetProperty("retryAfterSeconds").GetInt32());
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class StubCurrentUser(long userId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => null;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private sealed class StubShipmentRepo : IShipmentRepository
    {
        public List<Shipment> Shipments { get; } = [];
        public Task<List<CarrierDto>> GetActiveCarriersAsync(CancellationToken cancellationToken = default) => Task.FromResult<List<CarrierDto>>([]);
        public Task<List<CarrierDto>> GetAllCarriersAsync(CancellationToken cancellationToken = default) => Task.FromResult<List<CarrierDto>>([]);
        public Task<Carrier?> GetCarrierByIdAsync(int carrierId, CancellationToken cancellationToken = default) => Task.FromResult<Carrier?>(null);
        public Task<Carrier?> GetCarrierByIdForUpdateAsync(int carrierId, CancellationToken cancellationToken = default) => Task.FromResult<Carrier?>(null);
        public Task<bool> CarrierCodeExistsAsync(string carrierCode, int? excludeCarrierId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddCarrierAsync(Carrier carrier, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<ShipmentDto>> GetPagedAsync(ShipmentQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Shipment?> GetByIdWithOrderAsync(long shipmentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Shipments.FirstOrDefault(s => s.ShipmentId == shipmentId));
        public Task<ShipmentDto?> GetDtoByIdAsync(long shipmentId, CancellationToken cancellationToken = default)
        {
            var s = Shipments.FirstOrDefault(x => x.ShipmentId == shipmentId);
            return Task.FromResult(s == null ? null : new ShipmentDto { ShipmentId = s.ShipmentId, ShippingStatus = s.ShippingStatus });
        }
        public Task<ShipmentDto?> GetByTrackingForCustomerAsync(long customerId, string trackingNumber, CancellationToken cancellationToken = default) => Task.FromResult<ShipmentDto?>(null);
        public Task<SellerOrder?> GetSellerOrderForShipmentAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<bool> TrackingNumberExistsAsync(int carrierId, string trackingNumber, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddShipmentAsync(Shipment shipment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddTrackingEventAsync(ShipmentTrackingEvent trackingEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<long?> GetReturnLocationIdAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
        public Task AddReturnReceiptAsync(InventoryReceipt receipt, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class MinimalOrderRepo : IOrderRepository
    {
        public Task<Order?> GetByIdempotencyKeyAsync(long customerId, string idempotencyKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAddress?> GetCustomerAddressAsync(long customerId, long addressId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<CartItem>> GetCartItemsForCheckoutAsync(long customerId, IReadOnlyCollection<long>? cartItemIds, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Inventory>> GetSellablePlatformInventoriesAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddOrderAsync(Order order, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStockReservationAsync(StockReservation reservation, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStatusHistoryAsync(OrderStatusHistory history, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddPaymentAsync(Payment payment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveCartItems(IEnumerable<CartItem> items) { }
        public Task<PagedResult<OrderListItemDto>> GetCustomerOrdersPagedAsync(long customerId, OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetOrderDetailForCustomerAsync(long customerId, long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersPagedAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetAdminOrderDetailAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Order?> GetOrderWithDetailsForUpdateAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReservation>> GetActiveReservationsByOrderItemsAsync(IReadOnlyCollection<long> orderItemIds, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<SellerOrderListItemDto>> GetSellerOrdersPagedAsync(long sellerId, SellerOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderDetailDto?> GetSellerOrderDetailAsync(long sellerId, long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrder?> GetSellerOrderWithOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Order>> GetExpiredPendingOrdersAsync(DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderStatusCountsDto> GetCustomerOrderStatusCountsAsync(long customerId, CancellationToken cancellationToken = default) => Task.FromResult(new OrderStatusCountsDto());
        public Task<SellerOrderStatusCountsDto> GetSellerOrderStatusCountsAsync(long sellerId, CancellationToken cancellationToken = default) => Task.FromResult(new SellerOrderStatusCountsDto());
        public Task<List<SellerOrder>> GetDeliveredSellerOrdersOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default) => Task.FromResult<List<SellerOrder>>([]);
        public Task<List<InventoryIssue>> GetUnDispatchedIssuesBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<InventoryIssue>>([]);
    }

    [Fact]
    public async Task ShipmentService_BlocksPickedUpWhenSellerOrderNotYetDispatched()
    {
        var repo = new StubShipmentRepo();
        var order = new Order { OrderId = 1, CustomerId = 10, OrderCode = "ORD-1", OrderStatus = OrderStatuses.Processing };
        var so = new SellerOrder { SellerOrderId = 10, OrderId = 1, Status = SellerOrderStatuses.ReadyToShip, Order = order };
        order.SellerOrders.Add(so);
        repo.Shipments.Add(new Shipment { ShipmentId = 1, SellerOrderId = 10, TrackingNumber = "GHN-1", ShippingStatus = ShippingStatuses.Preparing, SellerOrder = so });

        var service = new ShipmentService(
            repo,
            new MinimalOrderRepo(),
            new StubUnitOfWork(),
            new StubCurrentUser(30, RoleNames.WarehouseStaff),
            new ShipmentQueryValidator(),
            new CreateShipmentRequestValidator(),
            new UpdateShipmentStatusRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.UpdateShipmentStatusAsync(1, new UpdateShipmentStatusRequestDto { Status = ShippingStatuses.PickedUp }));

        Assert.Equal(ErrorCodes.InvalidStatusTransition, ex.Code);
        Assert.Equal(409, ex.HttpStatus);
    }

    [Fact]
    public async Task ShipmentService_MultiSellerCod_DoesNotMarkPaidUntilAllActiveSellerOrdersDelivered()
    {
        var repo = new StubShipmentRepo();
        var codPayment = new Payment
        {
            PaymentId = 50,
            OrderId = 1,
            PaymentMethod = PaymentMethods.COD,
            PaymentStatus = PaymentStatuses.Pending,
            Amount = 300_000m
        };
        var order = new Order
        {
            OrderId = 1,
            CustomerId = 10,
            OrderCode = "ORD-MULTI",
            OrderStatus = OrderStatuses.PartiallyShipped,
            Payments = [codPayment]
        };
        var so1 = new SellerOrder { SellerOrderId = 10, OrderId = 1, Status = SellerOrderStatuses.Shipped, Order = order };
        var so2 = new SellerOrder { SellerOrderId = 11, OrderId = 1, Status = SellerOrderStatuses.Shipped, Order = order };
        order.SellerOrders.Add(so1);
        order.SellerOrders.Add(so2);

        repo.Shipments.Add(new Shipment { ShipmentId = 1, SellerOrderId = 10, TrackingNumber = "GHN-1", ShippingStatus = ShippingStatuses.InTransit, SellerOrder = so1 });
        repo.Shipments.Add(new Shipment { ShipmentId = 2, SellerOrderId = 11, TrackingNumber = "GHN-2", ShippingStatus = ShippingStatuses.InTransit, SellerOrder = so2 });

        var service = new ShipmentService(
            repo,
            new MinimalOrderRepo(),
            new StubUnitOfWork(),
            new StubCurrentUser(30, RoleNames.WarehouseStaff),
            new ShipmentQueryValidator(),
            new CreateShipmentRequestValidator(),
            new UpdateShipmentStatusRequestValidator());

        await service.UpdateShipmentStatusAsync(1, new UpdateShipmentStatusRequestDto { Status = ShippingStatuses.Delivered });
        Assert.Equal(PaymentStatuses.Pending, codPayment.PaymentStatus);

        await service.UpdateShipmentStatusAsync(2, new UpdateShipmentStatusRequestDto { Status = ShippingStatuses.Delivered });
        Assert.Equal(PaymentStatuses.Paid, codPayment.PaymentStatus);
    }

    [Fact]
    public async Task RefundService_ApproveAsync_RejectsUnpaidPayment()
    {
        var payment = new Payment
        {
            PaymentId = 77,
            OrderId = 1,
            Amount = 100_000m,
            PaymentStatus = PaymentStatuses.Pending
        };
        var refund = new Refund
        {
            RefundId = 9,
            PaymentId = 77,
            Amount = 50_000m,
            RefundStatus = RefundStatuses.Pending,
            Payment = payment
        };
        var refundRepo = new StubRefundRepoForAudit(payment, refund);
        var service = new RefundService(
            refundRepo,
            new StubUnitOfWork(),
            new StubCurrentUser(1, RoleNames.Admin),
            new RefundQueryValidator(),
            new RejectRefundRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.ApproveAsync(9));
        Assert.Equal(ErrorCodes.InvalidStatusTransition, ex.Code);
        Assert.Equal(409, ex.HttpStatus);
    }

    private sealed class StubRefundRepoForAudit(Payment payment, Refund refund) : IRefundRepository
    {
        public Task<PagedResult<RefundDto>> GetPagedAsync(RefundQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsAsync(long refundId, CancellationToken cancellationToken = default)
            => Task.FromResult(refund.RefundId == refundId ? refund : null);
        public Task<Refund?> GetByIdWithDetailsForUpdateAsync(long refundId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(refundId, cancellationToken);
        public Task<RefundDto?> GetDtoByIdAsync(long refundId, CancellationToken cancellationToken = default)
            => Task.FromResult<RefundDto?>(new RefundDto { RefundId = refund.RefundId, RefundStatus = refund.RefundStatus });
        public Task<Payment?> GetPaymentForUpdateAsync(long paymentId, CancellationToken cancellationToken = default)
            => Task.FromResult(payment.PaymentId == paymentId ? payment : null);
        public Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(long paymentId, CancellationToken cancellationToken = default)
            => Task.FromResult(refund.Amount);
        public Task<decimal> GetTotalCompletedRefundsForPaymentAsync(long paymentId, long? excludeRefundId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(0m);
        public Task<bool> ExistsForReturnRequestAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> IsSellerOrderFullyReturnedAsync(long sellerOrderId, long currentReturnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Refund r, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
