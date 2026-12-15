using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Shipping;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

public class Track2OrderAndShipmentTests
{
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class StubCurrentUser : ICurrentUser
    {
        public long? UserId { get; set; } = 100;
        public IReadOnlyList<string> Roles { get; set; } = [RoleNames.Customer];
        public long? SellerId => null;
        public bool IsAuthenticated => UserId.HasValue;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private sealed class SpyInventoryLedger : IInventoryLedgerService
    {
        public List<(long LocationId, long VariantId, int Qty)> ReleasedCalls { get; } = [];

        public Task IncreaseOnHandAsync(long warehouseId, long locationId, long variantId, int quantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task AdjustOnHandAsync(long warehouseId, long locationId, long variantId, int deltaQuantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task ReserveStockAtomicAsync(long inventoryId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task ReleaseReservationAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            ReleasedCalls.Add((locationId, variantId, quantity));
            return Task.CompletedTask;
        }

        public Task DispatchReservedStockAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task TransferAdjustmentAsync(long warehouseId, long sourceLocationId, long destinationLocationId, long variantId, int quantity, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task PutawayAsync(Application.DTOs.Warehouse.PutawayRequestDto request, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<PagedResult<Application.DTOs.Warehouse.InventoryItemDto>> GetInventoryAsync(Application.DTOs.Warehouse.InventoryQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Application.DTOs.Warehouse.VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<Application.DTOs.Warehouse.StockMovementDto>> GetStockMovementsAsync(Application.DTOs.Warehouse.StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Application.DTOs.Warehouse.StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubRefundRepo : IRefundRepository
    {
        public List<Refund> AddedRefunds { get; } = [];
        public Task<PagedResult<RefundDto>> GetPagedAsync(RefundQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsAsync(long refundId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsForUpdateAsync(long refundId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<RefundDto?> GetDtoByIdAsync(long refundId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Payment?> GetPaymentForUpdateAsync(long paymentId, CancellationToken cancellationToken = default) => Task.FromResult<Payment?>(null);
        public Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(long paymentId, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task<decimal> GetTotalCompletedRefundsForPaymentAsync(long paymentId, long? excludeRefundId = null, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task<bool> IsSellerOrderFullyReturnedAsync(long sellerOrderId, long completingReturnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> ExistsForReturnRequestAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Refund refund, CancellationToken cancellationToken = default)
        {
            AddedRefunds.Add(refund);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryOrderRepo : IOrderRepository
    {
        public Order? Order { get; set; }
        public OrderDetailDto? DetailDto { get; set; }
        public List<StockReservation> Reservations { get; } = [];
        public List<OrderStatusHistory> Histories { get; } = [];
        public List<InventoryIssue> UnDispatchedIssues { get; } = [];
        public List<SellerOrder> DeliveredCandidates { get; } = [];

        public Task<Order?> GetByIdempotencyKeyAsync(long customerId, string idempotencyKey, CancellationToken cancellationToken = default) => Task.FromResult<Order?>(null);
        public Task<UserAddress?> GetCustomerAddressAsync(long customerId, long addressId, CancellationToken cancellationToken = default) => Task.FromResult<UserAddress?>(null);
        public Task<List<CartItem>> GetCartItemsForCheckoutAsync(long customerId, IReadOnlyCollection<long>? cartItemIds, CancellationToken cancellationToken = default) => Task.FromResult(new List<CartItem>());
        public Task<List<Inventory>> GetSellablePlatformInventoriesAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult(new List<Inventory>());
        public Task AddOrderAsync(Order order, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStockReservationAsync(StockReservation reservation, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStatusHistoryAsync(OrderStatusHistory history, CancellationToken cancellationToken = default)
        {
            Histories.Add(history);
            return Task.CompletedTask;
        }
        public Task AddPaymentAsync(Payment payment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveCartItems(IEnumerable<CartItem> items) { }
        public Task<PagedResult<OrderListItemDto>> GetCustomerOrdersPagedAsync(long customerId, OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetOrderDetailForCustomerAsync(long customerId, long orderId, CancellationToken cancellationToken = default)
        {
            if (DetailDto != null && (Order == null || Order.CustomerId == customerId) && DetailDto.OrderId == orderId)
            {
                return Task.FromResult<OrderDetailDto?>(DetailDto);
            }
            if (Order != null && Order.OrderId == orderId && Order.CustomerId == customerId)
            {
                return Task.FromResult<OrderDetailDto?>(new OrderDetailDto
                {
                    OrderId = Order.OrderId,
                    OrderCode = Order.OrderCode,
                    OrderStatus = Order.OrderStatus,
                    CreatedAt = Order.CreatedAt,
                    SellerOrders = Order.SellerOrders.Select(so => new OrderSellerOrderDto
                    {
                        SellerOrderId = so.SellerOrderId,
                        SellerId = so.SellerId,
                        SellerBusinessName = "Shop A",
                        Status = so.Status,
                        Subtotal = so.Subtotal,
                        Items = so.Items.Select(i => new OrderItemDto
                        {
                            OrderItemId = i.OrderItemId,
                            VariantId = i.VariantId,
                            ProductName = "SP",
                            SKU = "SKU",
                            UnitPrice = i.UnitPrice,
                            Quantity = i.Quantity,
                            LineTotal = i.LineTotal
                        }).ToList()
                    }).ToList(),
                    StatusHistories = Histories.Select(h => new OrderStatusHistoryDto
                    {
                        HistoryId = h.HistoryId,
                        SellerOrderId = h.SellerOrderId,
                        FromStatus = h.FromStatus,
                        ToStatus = h.ToStatus,
                        Reason = h.Reason,
                        ChangedBy = h.ChangedBy,
                        CreatedAt = h.CreatedAt
                    }).ToList()
                });
            }
            return Task.FromResult<OrderDetailDto?>(null);
        }
        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersPagedAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetAdminOrderDetailAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Order?> GetOrderWithDetailsForUpdateAsync(long orderId, CancellationToken cancellationToken = default)
            => Task.FromResult(Order != null && Order.OrderId == orderId ? Order : null);
        public Task<List<StockReservation>> GetActiveReservationsByOrderItemsAsync(IReadOnlyCollection<long> orderItemIds, CancellationToken cancellationToken = default)
            => Task.FromResult(Reservations.Where(r => orderItemIds.Contains(r.OrderItemId) && r.Status == ReservationStatuses.Active).ToList());
        public Task<PagedResult<SellerOrderListItemDto>> GetSellerOrdersPagedAsync(long sellerId, SellerOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderDetailDto?> GetSellerOrderDetailAsync(long sellerId, long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrder?> GetSellerOrderWithOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<List<Order>> GetExpiredPendingOrdersAsync(DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(new List<Order>());
        public Task<List<SellerOrder>> GetDeliveredSellerOrdersOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(DeliveredCandidates.Where(so => so.Status == SellerOrderStatuses.Delivered).ToList());
        public Task<List<InventoryIssue>> GetUnDispatchedIssuesBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default)
            => Task.FromResult(UnDispatchedIssues.Where(i => i.SellerOrderId.HasValue && sellerOrderIds.Contains(i.SellerOrderId.Value)).ToList());
        public Task<OrderStatusCountsDto> GetCustomerOrderStatusCountsAsync(long customerId, CancellationToken cancellationToken = default) => Task.FromResult(new OrderStatusCountsDto());
        public Task<SellerOrderStatusCountsDto> GetSellerOrderStatusCountsAsync(long sellerId, CancellationToken cancellationToken = default) => Task.FromResult(new SellerOrderStatusCountsDto());
    }

    private sealed class InMemoryShipmentRepo : IShipmentRepository
    {
        public Shipment? Shipment { get; set; }
        public List<ShipmentTrackingEvent> Events { get; } = [];
        public List<InventoryReceipt> ReturnReceipts { get; } = [];
        public long? ReturnLocationId { get; set; } = 77;

        public Task<List<CarrierDto>> GetActiveCarriersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<CarrierDto>> GetAllCarriersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Carrier?> GetCarrierByIdAsync(int carrierId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Carrier?> GetCarrierByIdForUpdateAsync(int carrierId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> CarrierCodeExistsAsync(string carrierCode, int? excludeCarrierId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddCarrierAsync(Carrier carrier, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<ShipmentDto>> GetPagedAsync(ShipmentQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Shipment?> GetByIdWithOrderAsync(long shipmentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Shipment != null && Shipment.ShipmentId == shipmentId ? Shipment : null);
        public Task<ShipmentDto?> GetDtoByIdAsync(long shipmentId, CancellationToken cancellationToken = default)
        {
            if (Shipment == null || Shipment.ShipmentId != shipmentId) return Task.FromResult<ShipmentDto?>(null);
            return Task.FromResult<ShipmentDto?>(new ShipmentDto
            {
                ShipmentId = Shipment.ShipmentId,
                SellerOrderId = Shipment.SellerOrderId,
                OrderId = Shipment.SellerOrder.OrderId,
                OrderCode = Shipment.SellerOrder.Order.OrderCode,
                TrackingNumber = Shipment.TrackingNumber,
                ShippingStatus = Shipment.ShippingStatus,
                DeliveryAttempts = Shipment.DeliveryAttempts,
                FailedReason = Shipment.FailedReason,
                TrackingEvents = Events.OrderByDescending(e => e.EventTime).Select(e => new ShipmentTrackingEventDto
                {
                    EventId = e.EventId,
                    ShipmentId = e.ShipmentId,
                    Milestone = e.Milestone,
                    Title = e.Title,
                    Description = e.Description,
                    EventTime = e.EventTime
                }).ToList()
            });
        }
        public Task<ShipmentDto?> GetByTrackingForCustomerAsync(long customerId, string trackingNumber, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> TrackingNumberExistsAsync(int carrierId, string trackingNumber, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<SellerOrder?> GetSellerOrderForShipmentAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task AddShipmentAsync(Shipment shipment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddTrackingEventAsync(ShipmentTrackingEvent trackingEvent, CancellationToken cancellationToken = default)
        {
            Events.Add(trackingEvent);
            return Task.CompletedTask;
        }
        public Task<long?> GetReturnLocationIdAsync(long warehouseId, CancellationToken cancellationToken = default)
            => Task.FromResult(ReturnLocationId);
        public Task AddReturnReceiptAsync(InventoryReceipt receipt, CancellationToken cancellationToken = default)
        {
            ReturnReceipts.Add(receipt);
            return Task.CompletedTask;
        }
    }

    private sealed class StubIssueRepo : IInventoryIssueRepository
    {
        private readonly InMemoryOrderRepo? _orderRepo;
        public StubIssueRepo(InMemoryOrderRepo? orderRepo = null) => _orderRepo = orderRepo;

        public Task<PagedResult<ECommerceWarehouse.Application.DTOs.Warehouse.IssueDto>> GetPagedAsync(ECommerceWarehouse.Application.DTOs.Warehouse.IssueQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsForUpdateAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ECommerceWarehouse.Application.DTOs.Warehouse.IssueDto?> GetDtoByIdAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsForSellerOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<List<InventoryIssue>> GetBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default)
            => Task.FromResult(_orderRepo == null
                ? new List<InventoryIssue>()
                : _orderRepo.UnDispatchedIssues.Where(i => i.SellerOrderId.HasValue && sellerOrderIds.Contains(i.SellerOrderId.Value)).ToList());
        public Task AddAsync(InventoryIssue issue, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static OrderService CreateOrderService(
        InMemoryOrderRepo orderRepo,
        SpyInventoryLedger? ledger = null,
        StubRefundRepo? refundRepo = null,
        ICurrentUser? user = null,
        IConfiguration? config = null)
        => new(
            orderRepo,
            refundRepo ?? new StubRefundRepo(),
            new StubIssueRepo(orderRepo),
            ledger ?? new SpyInventoryLedger(),
            new StubUnitOfWork(),
            user ?? new StubCurrentUser(),
            new CheckoutRequestValidator(),
            new CancelOrderRequestValidator(),
            new OrderQueryValidator(),
            new CreatePaymentRequestValidator(),
            trackingPositionService: new TrackingPositionService(config),
            trackingEventWriter: new TrackingEventWriter(orderRepo),
            configuration: config);

    private static ShipmentService CreateShipmentService(
        InMemoryShipmentRepo shipmentRepo,
        InMemoryOrderRepo orderRepo,
        ICurrentUser? user = null,
        IConfiguration? config = null)
        => new(
            shipmentRepo,
            orderRepo,
            new StubUnitOfWork(),
            user ?? new StubCurrentUser { UserId = 500, Roles = [RoleNames.WarehouseManager] },
            new ShipmentQueryValidator(),
            new CreateShipmentRequestValidator(),
            new UpdateShipmentStatusRequestValidator(),
            new TrackingPositionService(config),
            new TrackingEventWriter(orderRepo, shipmentRepo),
            config);

    [Fact]
    public async Task GetMyOrderTracking_ReturnsMergedSortedTimelineAndFiveStepStepper()
    {
        var t0 = DateTime.UtcNow.AddHours(-5);
        var orderRepo = new InMemoryOrderRepo
        {
            DetailDto = new OrderDetailDto
            {
                OrderId = 1,
                OrderCode = "ORD-1",
                OrderStatus = OrderStatuses.PartiallyShipped,
                CreatedAt = t0,
                SellerOrders =
                [
                    new OrderSellerOrderDto
                    {
                        SellerOrderId = 10,
                        SellerId = 20,
                        SellerBusinessName = "Shop Test",
                        Status = SellerOrderStatuses.Shipped,
                        Subtotal = 200000,
                        Shipment = new OrderShipmentDto
                        {
                            ShipmentId = 99,
                            CarrierName = "GHN",
                            TrackingNumber = "GHN-123",
                            ShippingStatus = ShippingStatuses.InTransit,
                            ShippedAt = t0.AddHours(3),
                            TrackingEvents =
                            [
                                new ShipmentTrackingEventDto
                                {
                                    EventId = 2,
                                    ShipmentId = 99,
                                    Milestone = "OutForDelivery",
                                    Title = "Đơn hàng đang trên đường giao tới bạn",
                                    EventTime = t0.AddHours(4)
                                }
                            ]
                        }
                    }
                ],
                StatusHistories =
                [
                    new OrderStatusHistoryDto
                    {
                        HistoryId = 1,
                        SellerOrderId = null,
                        ToStatus = OrderStatuses.Confirmed,
                        Reason = "Đặt đơn",
                        CreatedAt = t0
                    },
                    new OrderStatusHistoryDto
                    {
                        HistoryId = 2,
                        SellerOrderId = 10,
                        ToStatus = SellerOrderStatuses.Preparing,
                        Reason = "Kho đang soạn",
                        CreatedAt = t0.AddHours(2)
                    }
                ]
            }
        };

        var service = CreateOrderService(orderRepo);
        var tracking = await service.GetMyOrderTrackingAsync(1);

        Assert.Single(tracking.Packages);
        var pkg = tracking.Packages[0];
        Assert.Equal("Shipping", pkg.CurrentStepKey);
        Assert.Equal(3, pkg.CurrentStepIndex);
        Assert.Equal(5, pkg.Steps.Count);
        Assert.True(pkg.Steps[0].IsCompleted);
        Assert.True(pkg.Steps[3].IsCurrent);
        Assert.False(pkg.Steps[4].IsCompleted);
        Assert.Equal(3, pkg.Timeline.Count);
        Assert.True(pkg.Timeline[0].EventTime >= pkg.Timeline[1].EventTime);
        Assert.True(pkg.Timeline[1].EventTime >= pkg.Timeline[2].EventTime);
    }

    [Fact]
    public async Task ConfirmReceived_DeliveredTransitionsToCompletedAndUpdatesOrderStatus()
    {
        var order = new Order
        {
            OrderId = 1,
            OrderCode = "ORD-1",
            CustomerId = 100,
            OrderStatus = OrderStatuses.Shipped,
            SellerOrders =
            [
                new SellerOrder
                {
                    SellerOrderId = 10,
                    OrderId = 1,
                    SellerId = 20,
                    Status = SellerOrderStatuses.Delivered,
                    Subtotal = 100000
                }
            ]
        };
        order.SellerOrders.First().Order = order;

        var orderRepo = new InMemoryOrderRepo { Order = order };
        var service = CreateOrderService(orderRepo);

        var result = await service.ConfirmReceivedAsync(1, 10);

        Assert.Equal(SellerOrderStatuses.Completed, order.SellerOrders.First().Status);
        Assert.Equal(OrderStatuses.Completed, result.OrderStatus);
        Assert.Contains(orderRepo.Histories, h => h.ToStatus == SellerOrderStatuses.Completed && h.SellerOrderId == 10);
    }

    [Fact]
    public async Task ConfirmReceived_NonDelivered_ThrowsInvalidStatusTransition()
    {
        var order = new Order
        {
            OrderId = 1,
            OrderCode = "ORD-1",
            CustomerId = 100,
            OrderStatus = OrderStatuses.Shipped,
            SellerOrders =
            [
                new SellerOrder
                {
                    SellerOrderId = 10,
                    OrderId = 1,
                    SellerId = 20,
                    Status = SellerOrderStatuses.Shipped,
                    Subtotal = 100000
                }
            ]
        };

        var service = CreateOrderService(new InMemoryOrderRepo { Order = order });
        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.ConfirmReceivedAsync(1, 10));
        Assert.Equal(ErrorCodes.InvalidStatusTransition, ex.Code);
        Assert.Equal(409, ex.HttpStatus);
    }

    [Fact]
    public async Task AutoCompleteDeliveredOrders_CompletesEligibleOrdersIdempotently()
    {
        var order = new Order
        {
            OrderId = 2,
            OrderCode = "ORD-2",
            CustomerId = 100,
            OrderStatus = OrderStatuses.Completed
        };
        var so = new SellerOrder
        {
            SellerOrderId = 20,
            OrderId = 2,
            SellerId = 30,
            Status = SellerOrderStatuses.Delivered,
            Order = order
        };
        order.SellerOrders.Add(so);

        var orderRepo = new InMemoryOrderRepo { Order = order };
        orderRepo.DeliveredCandidates.Add(so);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Order:AutoCompleteDays"] = "7",
                ["Tracking:TimeScale"] = "1"
            })
            .Build();

        var service = CreateOrderService(orderRepo, config: config);

        var firstCount = await service.AutoCompleteDeliveredOrdersAsync();
        var secondCount = await service.AutoCompleteDeliveredOrdersAsync();

        Assert.Equal(1, firstCount);
        Assert.Equal(0, secondCount);
        Assert.Equal(SellerOrderStatuses.Completed, so.Status);
    }

    [Fact]
    public async Task CancelMySellerOrder_AllowsCancellingOnePackageWhileAnotherIsShipped()
    {
        var order = new Order
        {
            OrderId = 5,
            OrderCode = "ORD-5",
            CustomerId = 100,
            OrderStatus = OrderStatuses.PartiallyShipped,
            Payments = [new Payment { PaymentId = 1, PaymentStatus = PaymentStatuses.Paid, Amount = 300000 }],
            SellerOrders =
            [
                new SellerOrder
                {
                    SellerOrderId = 51,
                    OrderId = 5,
                    SellerId = 1,
                    Status = SellerOrderStatuses.Shipped,
                    Subtotal = 100000,
                    Items = [new OrderItem { OrderItemId = 501, VariantId = 1, Quantity = 1 }]
                },
                new SellerOrder
                {
                    SellerOrderId = 52,
                    OrderId = 5,
                    SellerId = 2,
                    Status = SellerOrderStatuses.Confirmed,
                    Subtotal = 200000,
                    Items = [new OrderItem { OrderItemId = 502, VariantId = 2, Quantity = 2 }]
                }
            ]
        };
        foreach (var s in order.SellerOrders) s.Order = order;

        var orderRepo = new InMemoryOrderRepo { Order = order };
        orderRepo.Reservations.Add(new StockReservation
        {
            ReservationId = 9,
            OrderItemId = 502,
            LocationId = 11,
            VariantId = 2,
            Quantity = 2,
            Status = ReservationStatuses.Active
        });
        var issue = new InventoryIssue { IssueId = 88, SellerOrderId = 52, Status = IssueStatuses.Approved };
        orderRepo.UnDispatchedIssues.Add(issue);

        var ledger = new SpyInventoryLedger();
        var refundRepo = new StubRefundRepo();
        var service = CreateOrderService(orderRepo, ledger, refundRepo);

        var result = await service.CancelMySellerOrderAsync(5, 52, new CancelOrderRequestDto { Reason = "Đổi ý" });

        Assert.Equal(SellerOrderStatuses.Cancelled, order.SellerOrders.Last().Status);
        Assert.Equal(100, order.SellerOrders.Last().CancelledBy);
        Assert.Equal(IssueStatuses.Cancelled, issue.Status);
        Assert.Single(ledger.ReleasedCalls);
        Assert.Single(refundRepo.AddedRefunds);
        Assert.Equal(200000, refundRepo.AddedRefunds[0].Amount);
        Assert.Equal(OrderStatuses.Shipped, result.OrderStatus);
    }

    [Fact]
    public async Task FailRedeliverReturn_EnforcesMaxAttemptsAndCreatesDraftReturnReceipt()
    {
        var order = new Order { OrderId = 9, OrderCode = "ORD-9", CustomerId = 100, OrderStatus = OrderStatuses.Shipped };
        var so = new SellerOrder
        {
            SellerOrderId = 90,
            OrderId = 9,
            SellerId = 12,
            WarehouseId = 1,
            Status = SellerOrderStatuses.Shipped,
            Order = order,
            Items = [new OrderItem { OrderItemId = 901, VariantId = 55, Quantity = 2 }]
        };
        order.SellerOrders.Add(so);

        var shipment = new Shipment
        {
            ShipmentId = 999,
            SellerOrderId = 90,
            SellerOrder = so,
            TrackingNumber = "TRK-999",
            ShippingStatus = ShippingStatuses.InTransit,
            DeliveryAttempts = 0
        };

        var orderRepo = new InMemoryOrderRepo { Order = order };
        var shipmentRepo = new InMemoryShipmentRepo { Shipment = shipment };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Tracking:MaxDeliveryAttempts"] = "3" })
            .Build();
        var service = CreateShipmentService(shipmentRepo, orderRepo, config: config);

        // Attempt 1 fail & redeliver
        await service.FailShipmentAsync(999, new FailShipmentRequestDto { Reason = "Không nghe máy" });
        Assert.Equal(1, shipment.DeliveryAttempts);
        Assert.Equal(SellerOrderStatuses.DeliveryFailed, so.Status);
        await service.RedeliverShipmentAsync(999);
        Assert.Equal(ShippingStatuses.InTransit, shipment.ShippingStatus);
        Assert.Equal(SellerOrderStatuses.Shipped, so.Status);

        // Attempt 2 fail & redeliver
        await service.FailShipmentAsync(999, new FailShipmentRequestDto { Reason = "Vắng nhà" });
        Assert.Equal(2, shipment.DeliveryAttempts);
        await service.RedeliverShipmentAsync(999);

        // Attempt 3 fail -> redeliver blocked, must return
        await service.FailShipmentAsync(999, new FailShipmentRequestDto { Reason = "Thuê bao" });
        Assert.Equal(3, shipment.DeliveryAttempts);
        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.RedeliverShipmentAsync(999));
        Assert.Equal(ErrorCodes.InvalidStatusTransition, ex.Code);

        var returned = await service.ReturnShipmentAsync(999, new ReturnShipmentRequestDto { Reason = "Hoàn về kho" });
        Assert.Equal(ShippingStatuses.Returned, returned.ShippingStatus);
        Assert.Equal(SellerOrderStatuses.Returned, so.Status);
        Assert.Single(shipmentRepo.ReturnReceipts);
        Assert.Equal(ReceiptTypes.CustomerReturn, shipmentRepo.ReturnReceipts[0].ReceiptType);
        Assert.Equal(ReceiptStatuses.Draft, shipmentRepo.ReturnReceipts[0].Status);
        Assert.Equal(77, shipmentRepo.ReturnReceipts[0].Details.First().LocationId);
    }
}
