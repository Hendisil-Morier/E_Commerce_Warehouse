using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Application.Validators.Shipping;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm M3:
/// - BUG-M03: ReturnService.CreateReturnRequestAsync chống race vượt SL mua, kiểm tra hạn 7 ngày sau giao, chặn đơn đã đối soát.
/// - BUG-M12: ShipmentService chặn nhiều vận đơn active & thiếu khu Returns; WarehouseService chặn tắt kho còn tồn; ReceiptService chặn TransferId/ReturnRequestId không tồn tại.
/// </summary>
public class ReturnsAndLogisticsMediumBugsUnitTests
{
    private sealed class SerializedUnitOfWork : IUnitOfWork
    {
        private readonly SemaphoreSlim _lock = new(1, 1);
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            await _lock.WaitAsync(cancellationToken);
            try { await operation(cancellationToken); }
            finally { _lock.Release(); }
        }
        public void Dispose() => _lock.Dispose();
    }

    private sealed class StubActor(long userId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => null;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private sealed class StubApprovedSellerResolver : IApprovedSellerResolver
    {
        public Task<ECommerceWarehouse.Domain.Entities.Seller.Seller> RequireApprovedSellerAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ECommerceWarehouse.Domain.Entities.Seller.Seller { SellerId = 1, Status = SellerStatus.Approved });
    }

    private sealed class NoopLedger : IInventoryLedgerService
    {
        public Task IncreaseOnHandAsync(long warehouseId, long locationId, long variantId, int quantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AdjustOnHandAsync(long warehouseId, long locationId, long variantId, int deltaQuantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReserveStockAtomicAsync(long inventoryId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseReservationAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DispatchReservedStockAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TransferAdjustmentAsync(long warehouseId, long sourceLocationId, long destinationLocationId, long variantId, int quantity, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PutawayAsync(Application.DTOs.Warehouse.PutawayRequestDto request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<Application.DTOs.Warehouse.InventoryItemDto>> GetInventoryAsync(Application.DTOs.Warehouse.InventoryQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Application.DTOs.Warehouse.VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<Application.DTOs.Warehouse.StockMovementDto>> GetStockMovementsAsync(Application.DTOs.Warehouse.StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Application.DTOs.Warehouse.StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class InMemoryReturnRepo : IReturnRepository
    {
        public SellerOrder? SellerOrder { get; set; }
        public List<ReturnRequest> Requests { get; } = [];
        public int DelayMs { get; set; }
        public bool IsSettled { get; set; }

        public Task<SellerOrder?> GetSellerOrderForReturnAsync(long sellerOrderId, CancellationToken cancellationToken = default)
            => Task.FromResult(SellerOrder?.SellerOrderId == sellerOrderId ? SellerOrder : null);

        public Task<SellerOrder?> GetSellerOrderForReturnForUpdateAsync(long sellerOrderId, CancellationToken cancellationToken = default)
            => GetSellerOrderForReturnAsync(sellerOrderId, cancellationToken);

        public Task<bool> IsSellerOrderSettledAsync(long sellerOrderId, CancellationToken cancellationToken = default)
            => Task.FromResult(IsSettled);

        public async Task<int> GetAlreadyReturnedQuantityAsync(long orderItemId, CancellationToken cancellationToken = default)
        {
            if (DelayMs > 0) await Task.Delay(DelayMs, cancellationToken);
            lock (Requests)
            {
                return Requests
                    .Where(r => r.Status != ReturnStatuses.Rejected && r.Status != ReturnStatuses.Cancelled)
                    .SelectMany(r => r.Items)
                    .Where(i => i.OrderItemId == orderItemId)
                    .Sum(i => i.Quantity);
            }
        }

        public Task<PagedResult<ReturnRequestDto>> GetPagedAsync(ReturnQueryDto query, long? customerIdFilter = null, long? sellerIdFilter = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ReturnRequest?> GetByIdWithDetailsAsync(long returnRequestId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ReturnRequest?> GetByIdWithDetailsForUpdateAsync(long returnRequestId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ReturnRequestDto?> GetDtoByIdAsync(long returnRequestId, CancellationToken cancellationToken = default)
        {
            lock (Requests)
            {
                var rr = Requests.FirstOrDefault(r => r.ReturnRequestId == returnRequestId);
                return Task.FromResult<ReturnRequestDto?>(rr == null ? null : new ReturnRequestDto
                {
                    ReturnRequestId = rr.ReturnRequestId,
                    RequestCode = rr.RequestCode,
                    SellerOrderId = rr.SellerOrderId,
                    CustomerId = rr.CustomerId,
                    Status = rr.Status
                });
            }
        }
        public Task<WarehouseLocation?> GetReturnZoneLocationAsync(long warehouseId, long? preferredLocationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(null);
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(null);
        public Task AddAsync(ReturnRequest returnRequest, CancellationToken cancellationToken = default)
        {
            lock (Requests)
            {
                returnRequest.ReturnRequestId = Requests.Count + 1;
                Requests.Add(returnRequest);
            }
            return Task.CompletedTask;
        }
    }

    private sealed class StubRefundRepo : IRefundRepository
    {
        public Task<PagedResult<RefundDto>> GetPagedAsync(RefundQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsAsync(long refundId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsForUpdateAsync(long refundId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<RefundDto?> GetDtoByIdAsync(long refundId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Payment?> GetPaymentForUpdateAsync(long paymentId, CancellationToken cancellationToken = default) => Task.FromResult<Payment?>(null);
        public Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(long paymentId, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task<decimal> GetTotalCompletedRefundsForPaymentAsync(long paymentId, long? excludeRefundId = null, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task<bool> IsSellerOrderFullyReturnedAsync(long sellerOrderId, long completingReturnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> ExistsForReturnRequestAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Refund refund, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    // ==================== BUG-M03 ====================

    [Fact]
    public async Task ReturnService_CreateReturnRequestAsync_After7DaysSinceDelivered_Throws409ReturnNotEligible()
    {
        var deliveredTenDaysAgo = DateTime.UtcNow.AddDays(-10);
        var so = new SellerOrder
        {
            SellerOrderId = 10,
            OrderId = 1,
            SellerId = 5,
            Status = SellerOrderStatuses.Delivered,
            UpdatedAt = deliveredTenDaysAgo,
            Order = new Order { OrderId = 1, CustomerId = 100, OrderCode = "ORD-OLD" },
            Shipments = [new Shipment { ShipmentId = 1, SellerOrderId = 10, ShippingStatus = ShippingStatuses.Delivered, DeliveredAt = deliveredTenDaysAgo }],
            Items = [new OrderItem { OrderItemId = 100, SellerOrderId = 10, VariantId = 1, ProductNameSnapshot = "SP A", Quantity = 1, UnitPrice = 100_000m }]
        };

        var repo = new InMemoryReturnRepo { SellerOrder = so };
        using var uow = new SerializedUnitOfWork();
        var service = new ReturnService(
            repo,
            new StubRefundRepo(),
            new NoopLedger(),
            new StubApprovedSellerResolver(),
            uow,
            new StubActor(100, RoleNames.Customer),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateReturnRequestAsync(10, new CreateReturnRequestDto
            {
                Reason = "Hàng lỗi sau 10 ngày",
                Items = [new CreateReturnItemDto { OrderItemId = 100, Quantity = 1 }]
            }));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.ReturnNotEligible, ex.Code);
    }

    [Fact]
    public async Task ReturnService_CreateReturnRequestAsync_ConcurrentRequestsExceedingQty_OnlyOneSucceeds()
    {
        var so = new SellerOrder
        {
            SellerOrderId = 11,
            OrderId = 2,
            SellerId = 5,
            Status = SellerOrderStatuses.Delivered,
            UpdatedAt = DateTime.UtcNow.AddDays(-1),
            Order = new Order { OrderId = 2, CustomerId = 100, OrderCode = "ORD-RACE" },
            Shipments = [new Shipment { ShipmentId = 2, SellerOrderId = 11, ShippingStatus = ShippingStatuses.Delivered, DeliveredAt = DateTime.UtcNow.AddDays(-1) }],
            Items = [new OrderItem { OrderItemId = 101, SellerOrderId = 11, VariantId = 1, ProductNameSnapshot = "SP B", Quantity = 1, UnitPrice = 100_000m }]
        };

        var repo = new InMemoryReturnRepo { SellerOrder = so, DelayMs = 30 };
        using var uow = new SerializedUnitOfWork();
        var service = new ReturnService(
            repo,
            new StubRefundRepo(),
            new NoopLedger(),
            new StubApprovedSellerResolver(),
            uow,
            new StubActor(100, RoleNames.Customer),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator());

        var req = new CreateReturnRequestDto
        {
            Reason = "Gửi trả song song",
            Items = [new CreateReturnItemDto { OrderItemId = 101, Quantity = 1 }]
        };

        var t1 = Task.Run(async () =>
        {
            try { await service.CreateReturnRequestAsync(11, req); return (Success: true, Code: (string?)null); }
            catch (BusinessException ex) { return (Success: false, Code: (string?)ex.Code); }
        });
        var t2 = Task.Run(async () =>
        {
            try { await service.CreateReturnRequestAsync(11, req); return (Success: true, Code: (string?)null); }
            catch (BusinessException ex) { return (Success: false, Code: (string?)ex.Code); }
        });

        var results = await Task.WhenAll(t1, t2);
        Assert.Equal(1, results.Count(r => r.Success));
        Assert.Single(results, r => !r.Success && r.Code == ErrorCodes.ReturnNotEligible);
        Assert.Single(repo.Requests);
    }

    // ==================== BUG-M12 (ShipmentService) ====================

    private sealed class StubShipmentRepo : IShipmentRepository
    {
        public List<Carrier> Carriers { get; } = [new() { CarrierId = 1, CarrierCode = "GHN", CarrierName = "GHN", IsActive = true }];
        public List<SellerOrder> SellerOrders { get; } = [];
        public List<Shipment> Shipments { get; } = [];
        public long? ReturnLocationId { get; set; }

        public Task<List<CarrierDto>> GetActiveCarriersAsync(CancellationToken cancellationToken = default) => Task.FromResult<List<CarrierDto>>([]);
        public Task<List<CarrierDto>> GetAllCarriersAsync(CancellationToken cancellationToken = default) => Task.FromResult<List<CarrierDto>>([]);
        public Task<Carrier?> GetCarrierByIdAsync(int carrierId, CancellationToken cancellationToken = default) => Task.FromResult(Carriers.FirstOrDefault(c => c.CarrierId == carrierId));
        public Task<Carrier?> GetCarrierByIdForUpdateAsync(int carrierId, CancellationToken cancellationToken = default) => Task.FromResult<Carrier?>(null);
        public Task<bool> CarrierCodeExistsAsync(string carrierCode, int? excludeCarrierId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddCarrierAsync(Carrier carrier, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<ShipmentDto>> GetPagedAsync(ShipmentQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Shipment?> GetByIdWithOrderAsync(long shipmentId, CancellationToken cancellationToken = default) => Task.FromResult(Shipments.FirstOrDefault(s => s.ShipmentId == shipmentId));
        public Task<ShipmentDto?> GetDtoByIdAsync(long shipmentId, CancellationToken cancellationToken = default)
        {
            var s = Shipments.FirstOrDefault(x => x.ShipmentId == shipmentId);
            return Task.FromResult<ShipmentDto?>(s == null ? null : new ShipmentDto { ShipmentId = s.ShipmentId, TrackingNumber = s.TrackingNumber, ShippingStatus = s.ShippingStatus });
        }
        public Task<ShipmentDto?> GetByTrackingForCustomerAsync(long customerId, string trackingNumber, CancellationToken cancellationToken = default) => Task.FromResult<ShipmentDto?>(null);
        public Task<SellerOrder?> GetSellerOrderForShipmentAsync(long sellerOrderId, CancellationToken cancellationToken = default)
            => Task.FromResult(SellerOrders.FirstOrDefault(so => so.SellerOrderId == sellerOrderId));
        public Task<bool> TrackingNumberExistsAsync(int carrierId, string trackingNumber, CancellationToken cancellationToken = default)
            => Task.FromResult(Shipments.Any(s => s.CarrierId == carrierId && s.TrackingNumber == trackingNumber));
        public Task AddShipmentAsync(Shipment shipment, CancellationToken cancellationToken = default)
        {
            shipment.ShipmentId = Shipments.Count + 1;
            Shipments.Add(shipment);
            return Task.CompletedTask;
        }
        public Task AddTrackingEventAsync(ShipmentTrackingEvent trackingEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<long?> GetReturnLocationIdAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(ReturnLocationId);
        public Task AddReturnReceiptAsync(InventoryReceipt receipt, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubOrderRepo : IOrderRepository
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
    public async Task ShipmentService_CreateShipmentAsync_WhenActiveShipmentExists_Throws409()
    {
        var repo = new StubShipmentRepo();
        var order = new Order { OrderId = 1, CustomerId = 100, OrderCode = "ORD-DUP-SHP", Payments = [] };
        var so = new SellerOrder
        {
            SellerOrderId = 50,
            OrderId = 1,
            Status = SellerOrderStatuses.ReadyToShip,
            Order = order,
            Shipments = [new Shipment { ShipmentId = 1, SellerOrderId = 50, TrackingNumber = "GHN-ACTIVE-1", ShippingStatus = ShippingStatuses.InTransit }]
        };
        repo.SellerOrders.Add(so);

        using var uow = new SerializedUnitOfWork();
        var service = new ShipmentService(
            repo,
            new StubOrderRepo(),
            uow,
            new StubActor(30, RoleNames.WarehouseStaff),
            new ShipmentQueryValidator(),
            new CreateShipmentRequestValidator(),
            new UpdateShipmentStatusRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateShipmentAsync(50, new CreateShipmentRequestDto { CarrierId = 1, TrackingNumber = "GHN-ACTIVE-2" }));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.BusinessRuleViolation, ex.Code);
    }

    [Fact]
    public async Task ShipmentService_UpdateShipmentStatusAsync_ReturnedWithoutReturnLocation_Throws409InvalidLocation()
    {
        var repo = new StubShipmentRepo { ReturnLocationId = null };
        var order = new Order { OrderId = 2, CustomerId = 100, OrderCode = "ORD-NO-RET-LOC" };
        var so = new SellerOrder
        {
            SellerOrderId = 60,
            OrderId = 2,
            SellerId = 5,
            WarehouseId = 1,
            Status = SellerOrderStatuses.DeliveryFailed,
            Order = order,
            Items = [new OrderItem { OrderItemId = 600, SellerOrderId = 60, VariantId = 10, Quantity = 1 }]
        };
        repo.Shipments.Add(new Shipment { ShipmentId = 60, SellerOrderId = 60, TrackingNumber = "GHN-FAIL-1", ShippingStatus = ShippingStatuses.Failed, SellerOrder = so });

        using var uow = new SerializedUnitOfWork();
        var service = new ShipmentService(
            repo,
            new StubOrderRepo(),
            uow,
            new StubActor(30, RoleNames.WarehouseStaff),
            new ShipmentQueryValidator(),
            new CreateShipmentRequestValidator(),
            new UpdateShipmentStatusRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.UpdateShipmentStatusAsync(60, new UpdateShipmentStatusRequestDto { Status = ShippingStatuses.Returned }));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidLocation, ex.Code);
    }

    // ==================== BUG-M03 (Settled Order) & BUG-M12 (Warehouse & Receipt) ====================

    [Fact]
    public async Task ReturnService_CreateReturnRequestAsync_AlreadySettledOrder_Throws409ReturnNotEligible()
    {
        var so = new SellerOrder
        {
            SellerOrderId = 12,
            OrderId = 3,
            SellerId = 5,
            Status = SellerOrderStatuses.Delivered,
            UpdatedAt = DateTime.UtcNow.AddDays(-1),
            Order = new Order { OrderId = 3, CustomerId = 100, OrderCode = "ORD-SETTLED" },
            Shipments = [new Shipment { ShipmentId = 3, SellerOrderId = 12, ShippingStatus = ShippingStatuses.Delivered, DeliveredAt = DateTime.UtcNow.AddDays(-1) }],
            Items = [new OrderItem { OrderItemId = 102, SellerOrderId = 12, VariantId = 1, ProductNameSnapshot = "SP C", Quantity = 1, UnitPrice = 100_000m }]
        };

        var repo = new InMemoryReturnRepo { SellerOrder = so, IsSettled = true };
        using var uow = new SerializedUnitOfWork();
        var service = new ReturnService(
            repo,
            new StubRefundRepo(),
            new NoopLedger(),
            new StubApprovedSellerResolver(),
            uow,
            new StubActor(100, RoleNames.Customer),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateReturnRequestAsync(12, new CreateReturnRequestDto
            {
                Reason = "Trả đơn đã đối soát",
                Items = [new CreateReturnItemDto { OrderItemId = 102, Quantity = 1 }]
            }));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.ReturnNotEligible, ex.Code);
    }

    private sealed class StubWarehouseRepoForM12(bool hasStock) : IWarehouseRepository
    {
        public Warehouse Wh { get; } = new() { WarehouseId = 1, WarehouseName = "Kho HN", WarehouseType = WarehouseTypes.Platform, IsActive = true };
        public WarehouseLocation Loc { get; } = new() { LocationId = 10, WarehouseId = 1, LocationCode = "A-01", StorageType = StorageTypes.Standard, IsSellable = true, IsActive = true };
        public Task<PagedResult<WarehouseDto>> GetPagedAsync(WarehouseQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Warehouse?> GetByIdAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult<Warehouse?>(warehouseId == 1 ? Wh : null);
        public Task<bool> WarehouseHasStockOrActiveReservationsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(hasStock);
        public Task<bool> SellerExistsAsync(long sellerId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task AddWarehouseAsync(Warehouse warehouse, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<List<WarehouseLocationDto>> GetLocationsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult<List<WarehouseLocationDto>>([]);
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(locationId == 10 ? Loc : null);
        public Task<WarehouseLocation?> GetLocationForUpdateAsync(long locationId, CancellationToken cancellationToken = default) => GetLocationByIdAsync(locationId, cancellationToken);
        public Task<bool> LocationHasStockAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> LocationCodeExistsAsync(long warehouseId, string locationCode, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddLocationAsync(WarehouseLocation location, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<(long WarehouseId, string WarehouseName, long LocationId)?> GetDefaultPlatformSellableLocationAsync(CancellationToken cancellationToken = default) => Task.FromResult<(long, string, long)?>(null);
    }

    private sealed class StubReceiptRepoForM12 : IReceiptRepository
    {
        public bool TransferExists { get; set; }
        public bool ReturnExists { get; set; }
        public Task<PagedResult<ReceiptDto>> GetPagedAsync(ReceiptQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryReceipt?> GetByIdWithDetailsAsync(long receiptId, CancellationToken cancellationToken = default) => Task.FromResult<InventoryReceipt?>(null);
        public Task<InventoryReceipt?> GetByIdWithDetailsForUpdateAsync(long receiptId, CancellationToken cancellationToken = default) => Task.FromResult<InventoryReceipt?>(null);
        public Task<ReceiptDto?> GetDtoByIdAsync(long receiptId, CancellationToken cancellationToken = default) => Task.FromResult<ReceiptDto?>(null);
        public Task<bool> VariantExistsAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<long?> GetVariantSellerIdAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(1);
        public Task<bool> TransferExistsAsync(long transferId, CancellationToken cancellationToken = default) => Task.FromResult(TransferExists);
        public Task<bool> ReturnRequestExistsAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(ReturnExists);
        public Task<List<ReceiptCatalogVariantOptionDto>> GetCatalogVariantOptionsAsync(string? search = null, long? sellerId = null, CancellationToken cancellationToken = default) => Task.FromResult(new List<ReceiptCatalogVariantOptionDto>());
        public Task AddAsync(InventoryReceipt receipt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Update(InventoryReceipt receipt) { }
    }

    [Fact]
    public async Task WarehouseService_SetWarehouseStatusAsync_DeactivatingWarehouseWithStock_Throws409()
    {
        var whRepo = new StubWarehouseRepoForM12(hasStock: true);
        using var uow = new SerializedUnitOfWork();
        var service = new WarehouseService(
            whRepo,
            uow,
            new WarehouseQueryValidator(),
            new CreateWarehouseRequestValidator(),
            new CreateWarehouseLocationRequestValidator());

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.SetWarehouseStatusAsync(1, false));
        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.BusinessRuleViolation, ex.Code);
        Assert.True(whRepo.Wh.IsActive);
    }

    [Fact]
    public async Task ReceiptService_CreateReceiptAsync_InvalidTransferOrReturnId_ThrowsNotFound404()
    {
        var receiptRepo = new StubReceiptRepoForM12 { TransferExists = false, ReturnExists = false };
        var whRepo = new StubWarehouseRepoForM12(hasStock: false);
        using var uow = new SerializedUnitOfWork();
        var service = new ReceiptService(
            receiptRepo,
            whRepo,
            new NoopLedger(),
            uow,
            new StubActor(10, RoleNames.WarehouseManager),
            new ReceiptQueryValidator(),
            new CreateReceiptRequestValidator());

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateReceiptAsync(new CreateReceiptRequestDto
        {
            WarehouseId = 1,
            ReceiptType = ReceiptTypes.TransferInbound,
            TransferId = 99999,
            Details = [new CreateReceiptDetailItemDto { VariantId = 1, LocationId = 10, Quantity = 2 }]
        }));

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateReceiptAsync(new CreateReceiptRequestDto
        {
            WarehouseId = 1,
            ReceiptType = ReceiptTypes.CustomerReturn,
            ReturnRequestId = 88888,
            Details = [new CreateReceiptDetailItemDto { VariantId = 1, LocationId = 10, Quantity = 1 }]
        }));
    }
}
