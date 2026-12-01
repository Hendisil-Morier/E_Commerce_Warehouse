using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm H4:
/// - BUG-H08: StockCountService.ApproveAsync tính delta theo tồn thực tế tại thời điểm duyệt.
/// - BUG-H11: ConfirmSellerOrderAsync tự giữ chỗ lại và tạo phiếu xuất mới khi phiếu xuất trước bị hủy.
/// </summary>
public class WarehouseHighBugsUnitTests
{
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
    }

    private sealed class MutableActor(long userId, long? sellerId, params string[] roles) : ICurrentUser
    {
        public long? UserId { get; set; } = userId;
        public IReadOnlyList<string> Roles { get; set; } = roles;
        public long? SellerId { get; set; } = sellerId;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult(SellerId);
    }

    private sealed class SpyLedger : IInventoryLedgerService
    {
        public List<(long LocationId, long VariantId, int Delta)> Adjustments { get; } = [];
        public List<(long InventoryId, int Qty)> Reserved { get; } = [];

        public Task IncreaseOnHandAsync(long warehouseId, long locationId, long variantId, int quantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AdjustOnHandAsync(long warehouseId, long locationId, long variantId, int deltaQuantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            Adjustments.Add((locationId, variantId, deltaQuantity));
            return Task.CompletedTask;
        }
        public Task ReserveStockAtomicAsync(long inventoryId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            Reserved.Add((inventoryId, quantity));
            return Task.CompletedTask;
        }
        public Task ReleaseReservationAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DispatchReservedStockAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TransferAdjustmentAsync(long warehouseId, long sourceLocationId, long destinationLocationId, long variantId, int quantity, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PutawayAsync(PutawayRequestDto request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<InventoryItemDto>> GetInventoryAsync(InventoryQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<StockMovementDto>> GetStockMovementsAsync(StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class InMemoryStockCountRepo : IStockCountRepository
    {
        public List<StockCount> Counts { get; } = [];
        public Dictionary<(long LocationId, long VariantId), int> LiveOnHand { get; } = new();

        public Task<PagedResult<StockCountListItemDto>> GetPagedAsync(StockCountQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StockCountDetailDto?> GetDetailDtoAsync(long stockCountId, CancellationToken cancellationToken = default)
        {
            var c = Counts.FirstOrDefault(x => x.StockCountId == stockCountId);
            if (c == null) return Task.FromResult<StockCountDetailDto?>(null);
            return Task.FromResult<StockCountDetailDto?>(new StockCountDetailDto
            {
                StockCountId = c.StockCountId,
                WarehouseId = c.WarehouseId,
                WarehouseName = "Kho",
                CountCode = c.CountCode,
                Status = c.Status,
                Details = c.Details.Select(d => new StockCountLineDto
                {
                    StockCountDetailId = d.StockCountDetailId,
                    LocationId = d.LocationId,
                    LocationCode = "A1",
                    VariantId = d.VariantId,
                    SKU = "SKU",
                    ProductName = "P",
                    SystemQuantity = d.SystemQuantity,
                    CountedQuantity = d.CountedQuantity
                }).ToList()
            });
        }
        public Task<StockCount?> GetByIdWithDetailsAsync(long stockCountId, CancellationToken cancellationToken = default)
            => Task.FromResult(Counts.FirstOrDefault(x => x.StockCountId == stockCountId));
        public Task<StockCount?> GetByIdWithDetailsForUpdateAsync(long stockCountId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(stockCountId, cancellationToken);
        public Task<bool> WarehouseExistsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<HashSet<long>> GetValidLocationIdsInWarehouseAsync(long warehouseId, IReadOnlyCollection<long> locationIds, CancellationToken cancellationToken = default)
            => Task.FromResult(locationIds.ToHashSet());
        public Task<HashSet<long>> GetValidVariantIdsAsync(IReadOnlyCollection<long> variantIds, CancellationToken cancellationToken = default)
            => Task.FromResult(variantIds.ToHashSet());
        public Task<Dictionary<(long LocationId, long VariantId), int>> GetSystemQuantitiesAsync(long warehouseId, IReadOnlyCollection<(long LocationId, long VariantId)> pairs, CancellationToken cancellationToken = default)
            => Task.FromResult(new Dictionary<(long LocationId, long VariantId), int>(LiveOnHand));
        public Task AddAsync(StockCount stockCount, CancellationToken cancellationToken = default)
        {
            stockCount.StockCountId = Counts.Count + 1;
            long detailId = 1;
            foreach (var d in stockCount.Details) d.StockCountDetailId = detailId++;
            Counts.Add(stockCount);
            return Task.CompletedTask;
        }
    }

    // ==================== BUG-H08 ====================

    [Fact]
    public async Task StockCountService_ApproveAsync_UsesLiveOnHandAtApprovalTime_NotStaleDraftSnapshot()
    {
        var repo = new InMemoryStockCountRepo();
        repo.LiveOnHand[(10, 100)] = 20; // Tồn lúc tạo Draft = 20

        var ledger = new SpyLedger();
        var actor = new MutableActor(50, null, RoleNames.WarehouseManager);
        var service = new StockCountService(
            repo,
            ledger,
            new StubUnitOfWork(),
            actor,
            new CreateStockCountRequestValidator(),
            new RecordStockCountRequestValidator());

        var created = await service.CreateAsync(new CreateStockCountRequestDto
        {
            WarehouseId = 1,
            Items = [new CreateStockCountItemDto { LocationId = 10, VariantId = 100 }]
        });
        Assert.Equal(20, created.Details[0].SystemQuantity);

        // Giữa lúc tạo Draft và lúc duyệt: xuất bán 5 cái -> tồn thực tế còn 15
        repo.LiveOnHand[(10, 100)] = 15;

        // Nhân viên kiểm kê đếm thực tế đúng 15 cái (không hề thất thoát!)
        await service.RecordAsync(created.StockCountId, new RecordStockCountRequestDto
        {
            SubmitForApproval = true,
            Items = [new RecordStockCountItemDto { StockCountDetailId = created.Details[0].StockCountDetailId, CountedQuantity = 15, Reason = "Khớp tồn hiện tại" }]
        });

        actor.UserId = 51;
        await service.ApproveAsync(created.StockCountId);

        // Delta thực tế phải là 15 - 15 = 0 -> KHÔNG được trừ oan -5!
        Assert.Empty(ledger.Adjustments);
        Assert.Equal(15, repo.Counts[0].Details.First().SystemQuantity);
    }

    // ==================== BUG-H11 ====================

    private sealed class InMemoryOrderRepoForH11 : IOrderRepository
    {
        public List<SellerOrder> SellerOrders { get; } = [];
        public List<Inventory> Inventories { get; } = [];
        public List<StockReservation> Reservations { get; } = [];
        private long _nextResId = 100;

        public Task<Order?> GetByIdempotencyKeyAsync(long customerId, string idempotencyKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAddress?> GetCustomerAddressAsync(long customerId, long addressId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<CartItem>> GetCartItemsForCheckoutAsync(long customerId, IReadOnlyCollection<long>? cartItemIds, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Inventory>> GetSellablePlatformInventoriesAsync(long variantId, CancellationToken cancellationToken = default)
            => Task.FromResult(Inventories.Where(i => i.VariantId == variantId).ToList());
        public Task AddOrderAsync(Order order, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStockReservationAsync(StockReservation reservation, CancellationToken cancellationToken = default)
        {
            reservation.ReservationId = ++_nextResId;
            Reservations.Add(reservation);
            return Task.CompletedTask;
        }
        public Task AddStatusHistoryAsync(OrderStatusHistory history, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddPaymentAsync(Payment payment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveCartItems(IEnumerable<CartItem> items) { }
        public Task<PagedResult<OrderListItemDto>> GetCustomerOrdersPagedAsync(long customerId, OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetOrderDetailForCustomerAsync(long customerId, long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersPagedAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetAdminOrderDetailAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Order?> GetOrderWithDetailsForUpdateAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReservation>> GetActiveReservationsByOrderItemsAsync(IReadOnlyCollection<long> orderItemIds, CancellationToken cancellationToken = default)
            => Task.FromResult(Reservations.Where(r => orderItemIds.Contains(r.OrderItemId) && r.Status == ReservationStatuses.Active).ToList());
        public Task<PagedResult<SellerOrderListItemDto>> GetSellerOrdersPagedAsync(long sellerId, SellerOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderDetailDto?> GetSellerOrderDetailAsync(long sellerId, long sellerOrderId, CancellationToken cancellationToken = default)
        {
            var so = SellerOrders.FirstOrDefault(x => x.SellerOrderId == sellerOrderId && x.SellerId == sellerId);
            if (so == null) return Task.FromResult<SellerOrderDetailDto?>(null);
            return Task.FromResult<SellerOrderDetailDto?>(new SellerOrderDetailDto
            {
                SellerOrderId = so.SellerOrderId,
                OrderId = so.OrderId,
                OrderCode = so.Order.OrderCode,
                SellerId = so.SellerId,
                Status = so.Status,
                OrderStatus = so.Order.OrderStatus
            });
        }
        public Task<SellerOrder?> GetSellerOrderWithOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default)
            => Task.FromResult(SellerOrders.FirstOrDefault(x => x.SellerOrderId == sellerOrderId));
        public Task<List<Order>> GetExpiredPendingOrdersAsync(DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderStatusCountsDto> GetCustomerOrderStatusCountsAsync(long customerId, CancellationToken cancellationToken = default) => Task.FromResult(new OrderStatusCountsDto());
        public Task<SellerOrderStatusCountsDto> GetSellerOrderStatusCountsAsync(long sellerId, CancellationToken cancellationToken = default) => Task.FromResult(new SellerOrderStatusCountsDto());
        public Task<List<SellerOrder>> GetDeliveredSellerOrdersOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default) => Task.FromResult<List<SellerOrder>>([]);
        public Task<List<InventoryIssue>> GetUnDispatchedIssuesBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<InventoryIssue>>([]);
    }

    private sealed class StubIssueRepo : IInventoryIssueRepository
    {
        public List<InventoryIssue> Issues { get; } = [];
        public Task<PagedResult<IssueDto>> GetPagedAsync(IssueQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsForUpdateAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IssueDto?> GetDtoByIdAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsForSellerOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default)
            => Task.FromResult(Issues.Any(i => i.SellerOrderId == sellerOrderId && i.Status != IssueStatuses.Cancelled));
        public Task<List<InventoryIssue>> GetBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default)
            => Task.FromResult(Issues.Where(i => i.SellerOrderId.HasValue && sellerOrderIds.Contains(i.SellerOrderId.Value)).ToList());
        public Task AddAsync(InventoryIssue issue, CancellationToken cancellationToken = default)
        {
            issue.IssueId = Issues.Count + 1;
            Issues.Add(issue);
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

    private sealed class StubApprovedSellerResolver(long sellerId) : IApprovedSellerResolver
    {
        public Task<ECommerceWarehouse.Domain.Entities.Seller.Seller> RequireApprovedSellerAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ECommerceWarehouse.Domain.Entities.Seller.Seller
            {
                SellerId = sellerId,
                Status = ECommerceWarehouse.Domain.Enums.SellerStatus.Approved
            });
    }

    [Fact]
    public async Task ConfirmSellerOrderAsync_AfterPreviousIssueCancelled_ReallocatesStockAndCreatesNewIssue()
    {
        var orderRepo = new InMemoryOrderRepoForH11();
        var issueRepo = new StubIssueRepo();
        var ledger = new SpyLedger();

        var order = new Order
        {
            OrderId = 1,
            OrderCode = "ORD-H11",
            OrderStatus = OrderStatuses.Confirmed,
            Payments = [new Payment { PaymentId = 1, OrderId = 1, PaymentMethod = PaymentMethods.COD, PaymentStatus = PaymentStatuses.Pending }]
        };
        var so = new SellerOrder
        {
            SellerOrderId = 10,
            OrderId = 1,
            SellerId = 5,
            WarehouseId = 1,
            Subtotal = 200_000m,
            Status = SellerOrderStatuses.Pending,
            Order = order,
            Items = [new OrderItem { OrderItemId = 100, SellerOrderId = 10, VariantId = 55, Quantity = 2, UnitPrice = 100_000m }]
        };
        order.SellerOrders.Add(so);
        orderRepo.SellerOrders.Add(so);

        // Phiếu xuất trước đã bị hủy và reservation cũ đã Released; kho vẫn còn tồn khả dụng trên kệ lành mạnh
        issueRepo.Issues.Add(new InventoryIssue { IssueId = 1, SellerOrderId = 10, Status = IssueStatuses.Cancelled });
        orderRepo.Inventories.Add(new Inventory { InventoryId = 900, WarehouseId = 1, LocationId = 20, VariantId = 55, QuantityOnHand = 10, QuantityReserved = 0 });

        var service = new SellerOrderService(
            orderRepo,
            new StubRefundRepo(),
            issueRepo,
            ledger,
            new StubApprovedSellerResolver(5),
            new StubUnitOfWork(),
            new MutableActor(50, sellerId: 5, RoleNames.Seller),
            new SellerOrderQueryValidator(),
            new CancelSellerOrderRequestValidator());

        await service.ConfirmSellerOrderAsync(10);

        Assert.Single(ledger.Reserved, r => r.InventoryId == 900 && r.Qty == 2);
        Assert.Single(orderRepo.Reservations, r => r.Status == ReservationStatuses.Active && r.LocationId == 20 && r.Quantity == 2);
        Assert.Single(issueRepo.Issues, i => i.Status == IssueStatuses.Draft && i.SellerOrderId == 10);
    }
}
