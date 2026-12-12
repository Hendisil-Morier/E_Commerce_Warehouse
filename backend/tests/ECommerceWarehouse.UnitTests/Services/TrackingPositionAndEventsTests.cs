using System.Reflection;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Shipping;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Controllers.Shipping;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.UnitTests.Services;

public class TrackingPositionAndEventsTests
{
    private sealed class FakeCurrentUser : ICurrentUser
    {
        public long? UserId => 77;
        public long? SellerId => null;
        public string? Email => "manager@test.vn";
        public string? FullName => "Warehouse Manager";
        public IReadOnlyList<string> Roles => [RoleNames.WarehouseManager];
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class StubOrderRepo : IOrderRepository
    {
        public Task<List<Domain.Entities.Warehouse.Inventory>> GetSellablePlatformInventoriesAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult<List<Domain.Entities.Warehouse.Inventory>>([]);
        public Task<int> ReserveInventoryAtomicallyAsync(long locationId, long variantId, int quantity, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task AddStockMovementAsync(Domain.Entities.Warehouse.StockMovement movement, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStockReservationAsync(Domain.Entities.Warehouse.StockReservation reservation, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddOrderAsync(Order order, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStatusHistoryAsync(OrderStatusHistory history, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<Order?> GetByIdempotencyKeyAsync(long customerId, string idempotencyKey, CancellationToken cancellationToken = default) => Task.FromResult<Order?>(null);
        public Task<PagedResult<OrderListItemDto>> GetCustomerOrdersPagedAsync(long customerId, OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetOrderDetailForCustomerAsync(long customerId, long orderId, CancellationToken cancellationToken = default) => Task.FromResult<OrderDetailDto?>(null);
        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersPagedAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetAdminOrderDetailAsync(long orderId, CancellationToken cancellationToken = default) => Task.FromResult<OrderDetailDto?>(null);
        public Task<Order?> GetOrderWithDetailsForUpdateAsync(long orderId, CancellationToken cancellationToken = default) => Task.FromResult<Order?>(null);
        public Task<List<Domain.Entities.Warehouse.StockReservation>> GetActiveReservationsByOrderItemsAsync(IReadOnlyCollection<long> orderItemIds, CancellationToken cancellationToken = default) => Task.FromResult<List<Domain.Entities.Warehouse.StockReservation>>([]);
        public Task<List<Order>> GetExpiredPendingOrdersAsync(DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<List<Order>>([]);
        public Task<List<SellerOrder>> GetDeliveredSellerOrdersOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default) => Task.FromResult<List<SellerOrder>>([]);
        public Task<List<ECommerceWarehouse.Domain.Entities.Warehouse.InventoryIssue>> GetUnDispatchedIssuesBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<ECommerceWarehouse.Domain.Entities.Warehouse.InventoryIssue>>([]);
        public Task<OrderStatusCountsDto> GetCustomerOrderStatusCountsAsync(long customerId, CancellationToken cancellationToken = default) => Task.FromResult(new OrderStatusCountsDto());
        public Task<SellerOrderStatusCountsDto> GetSellerOrderStatusCountsAsync(long sellerId, CancellationToken cancellationToken = default) => Task.FromResult(new SellerOrderStatusCountsDto());
        public Task<List<Domain.Entities.Customer.CartItem>> GetCartItemsForCheckoutAsync(long customerId, IReadOnlyCollection<long>? cartItemIds, CancellationToken cancellationToken = default) => Task.FromResult<List<Domain.Entities.Customer.CartItem>>([]);
        public Task RemoveCartItemsAsync(IReadOnlyCollection<Domain.Entities.Customer.CartItem> items, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<Domain.Entities.Customer.UserAddress?> GetCustomerAddressAsync(long customerId, long addressId, CancellationToken cancellationToken = default) => Task.FromResult<Domain.Entities.Customer.UserAddress?>(null);
        public Task AddPaymentAsync(Payment payment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveCartItems(IEnumerable<Domain.Entities.Customer.CartItem> items) { }
        public Task<PagedResult<SellerOrderListItemDto>> GetSellerOrdersPagedAsync(long sellerId, SellerOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderDetailDto?> GetSellerOrderDetailAsync(long sellerId, long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrderDetailDto?>(null);
        public Task<SellerOrder?> GetSellerOrderWithOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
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
            if (s == null) return Task.FromResult<ShipmentDto?>(null);
            return Task.FromResult<ShipmentDto?>(new ShipmentDto
            {
                ShipmentId = s.ShipmentId,
                SellerOrderId = s.SellerOrderId,
                ShippingStatus = s.ShippingStatus,
                TrackingEvents = s.TrackingEvents.Select(e => new ShipmentTrackingEventDto
                {
                    EventId = e.EventId,
                    ShipmentId = e.ShipmentId,
                    Milestone = e.Milestone,
                    Title = e.Title,
                    EventTime = e.EventTime
                }).ToList()
            });
        }
        public Task<ShipmentDto?> GetByTrackingForCustomerAsync(long customerId, string trackingNumber, CancellationToken cancellationToken = default) => Task.FromResult<ShipmentDto?>(null);
        public Task<SellerOrder?> GetSellerOrderForShipmentAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<bool> TrackingNumberExistsAsync(int carrierId, string trackingNumber, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddShipmentAsync(Shipment shipment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddTrackingEventAsync(ShipmentTrackingEvent trackingEvent, CancellationToken cancellationToken = default)
        {
            var s = Shipments.FirstOrDefault(x => x.ShipmentId == trackingEvent.ShipmentId);
            s?.TrackingEvents.Add(trackingEvent);
            return Task.CompletedTask;
        }
        public Task<long?> GetReturnLocationIdAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
        public Task AddReturnReceiptAsync(Domain.Entities.Warehouse.InventoryReceipt receipt, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static TrackingPositionService BuildPositionService(double timeScale = 1.0)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Tracking:TimeScale"] = timeScale.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Tracking:EtaRules:Under50KmDays"] = "1",
                ["Tracking:EtaRules:Under300KmDays"] = "2",
                ["Tracking:EtaRules:Under1000KmDays"] = "3",
                ["Tracking:EtaRules:Over1000KmDays"] = "5",
                ["Tracking:EtaRules:DefaultDaysIfNoCoords"] = "3",
            })
            .Build();
        return new TrackingPositionService(config);
    }

    [Fact]
    public void CalculateEtaDays_ReturnsExpectedDaysForAllDistanceBandsAndMissingCoords()
    {
        var svc = BuildPositionService();

        // < 50km (Hà Nội nội thành)
        Assert.Equal(1, svc.CalculateEtaDays(21.0285m, 105.8048m, 21.0350m, 105.8500m));
        // 50 - 300km (Hà Nội -> Hải Phòng ~90km)
        Assert.Equal(2, svc.CalculateEtaDays(21.0285m, 105.8048m, 20.8449m, 106.6881m));
        // 300 - 1000km (Hà Nội -> Đà Nẵng ~600km)
        Assert.Equal(3, svc.CalculateEtaDays(21.0285m, 105.8048m, 16.0544m, 108.2022m));
        // > 1000km (Hà Nội -> TP.HCM ~1150km)
        Assert.Equal(5, svc.CalculateEtaDays(21.0285m, 105.8048m, 10.7769m, 106.7009m));
        // Thiếu tọa độ
        Assert.Equal(3, svc.CalculateEtaDays(21.0285m, 105.8048m, null, null));
    }

    [Fact]
    public void ComputeEstimatedPosition_HandlesStartMiddleEndClampAndTimeScale()
    {
        var svcScale1 = BuildPositionService(1.0);
        var shippedAt = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var eta = shippedAt.AddDays(2); // 2 ngày

        var shipment = new OrderShipmentDto
        {
            ShippingStatus = ShippingStatuses.InTransit,
            ShippedAt = shippedAt,
            EstimatedDeliveryAt = eta,
            CreatedAt = shippedAt
        };

        // Chưa Shipped -> progress 0 tại kho
        var beforeShip = svcScale1.ComputeEstimatedPosition(SellerOrderStatuses.Preparing, null, 21m, 105m, 11m, 106m, shippedAt);
        Assert.Equal(0.0, beforeShip.Progress);
        Assert.Equal(21m, beforeShip.Lat);

        // Giữa đường (1 ngày / 2 ngày = 0.5)
        var mid = svcScale1.ComputeEstimatedPosition(SellerOrderStatuses.Shipped, shipment, 20m, 100m, 10m, 110m, shippedAt.AddDays(1));
        Assert.Equal(0.5, mid.Progress);
        Assert.Equal(15m, mid.Lat);
        Assert.Equal(105m, mid.Lng);

        // Vượt ETA -> clamp 1.0
        var over = svcScale1.ComputeEstimatedPosition(SellerOrderStatuses.Shipped, shipment, 20m, 100m, 10m, 110m, shippedAt.AddDays(5));
        Assert.Equal(1.0, over.Progress);
        Assert.Equal(10m, over.Lat);

        // TimeScale = 1440 (1 phút = 1 ngày): sau 1 phút trên ETA 2 ngày -> 0.5
        var svcScale1440 = BuildPositionService(1440.0);
        var scaledMid = svcScale1440.ComputeEstimatedPosition(SellerOrderStatuses.Shipped, shipment, 20m, 100m, 10m, 110m, shippedAt.AddMinutes(1));
        Assert.Equal(0.5, scaledMid.Progress);

        // Delivered -> 1.0
        var delivered = svcScale1.ComputeEstimatedPosition(SellerOrderStatuses.Delivered, shipment, 20m, 100m, 10m, 110m, shippedAt.AddMinutes(5));
        Assert.Equal(1.0, delivered.Progress);
    }

    [Fact]
    public async Task AddTrackingEvent_EnforcesOrderTimeRangeAndFinalStates()
    {
        var repo = new StubShipmentRepo();
        var t0 = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
        repo.Shipments.Add(new Shipment
        {
            ShipmentId = 1,
            SellerOrderId = 1,
            ShippingStatus = ShippingStatuses.InTransit,
            TrackingEvents =
            [
                new ShipmentTrackingEvent { EventId = 1, ShipmentId = 1, Milestone = "PickedUp", Title = "Đã lấy", EventTime = t0 }
            ]
        });

        var svc = new ShipmentService(
            repo,
            new StubOrderRepo(),
            new StubUnitOfWork(),
            new FakeCurrentUser(),
            new ShipmentQueryValidator(),
            new CreateShipmentRequestValidator(),
            new UpdateShipmentStatusRequestValidator());

        // Tọa độ ngoài khoảng
        await Assert.ThrowsAsync<BusinessException>(() => svc.AddTrackingEventAsync(1, new CreateShipmentTrackingEventRequestDto
        {
            Milestone = "InTransit",
            Title = "Qua trạm",
            Latitude = 95m
        }));

        // Thời gian lùi
        await Assert.ThrowsAsync<BusinessException>(() => svc.AddTrackingEventAsync(1, new CreateShipmentTrackingEventRequestDto
        {
            Milestone = "InTransit",
            Title = "Qua trạm",
            EventTime = t0.AddMinutes(-5)
        }));

        // Nhảy cóc PickedUp -> Delivered
        var jumpEx = await Assert.ThrowsAsync<BusinessException>(() => svc.AddTrackingEventAsync(1, new CreateShipmentTrackingEventRequestDto
        {
            Milestone = "Delivered",
            Title = "Giao xong",
            EventTime = t0.AddMinutes(10)
        }));
        Assert.Equal(ErrorCodes.InvalidStatusTransition, jumpEx.Code);

        // Hợp lệ: PickedUp -> ArrivedHub -> lưu CreatedByUserId = 77
        await svc.AddTrackingEventAsync(1, new CreateShipmentTrackingEventRequestDto
        {
            Milestone = "ArrivedHub",
            Title = "Đến kho trung chuyển",
            EventTime = t0.AddMinutes(10)
        });
        Assert.Equal(77, repo.Shipments[0].TrackingEvents.Last().CreatedByUserId);

        // Đã Delivered -> không cho thêm event
        repo.Shipments[0].ShippingStatus = ShippingStatuses.Delivered;
        var deliveredEx = await Assert.ThrowsAsync<BusinessException>(() => svc.AddTrackingEventAsync(1, new CreateShipmentTrackingEventRequestDto
        {
            Milestone = "OutForDelivery",
            Title = "Đi giao",
            EventTime = t0.AddMinutes(20)
        }));
        Assert.Equal(ErrorCodes.InvalidStatusTransition, deliveredEx.Code);
    }

    [Fact]
    public void AddTrackingEvent_ControllerEndpointRequiresWarehouseManagerOrAdminOnly()
    {
        var method = typeof(ShipmentsController).GetMethod(nameof(ShipmentsController.AddTrackingEvent));
        Assert.NotNull(method);
        var authAttr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.Contains(RoleNames.WarehouseManager, authAttr!.Roles!);
        Assert.Contains(RoleNames.Admin, authAttr.Roles!);
        Assert.DoesNotContain(RoleNames.WarehouseStaff, authAttr.Roles!);
    }
}
