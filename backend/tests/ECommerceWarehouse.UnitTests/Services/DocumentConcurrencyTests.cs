using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đồng thời (TOCTOU Race Condition) cho BUG-C07 trên cả 6 chứng từ:
/// InventoryReceipt, InventoryIssue, StockTransfer, StockCount, ReturnRequest, Refund.
/// Mô phỏng transaction được tuần tự hóa bằng khóa dòng InnoDB (SemaphoreSlim trong ExecuteInTransactionAsync):
/// nếu service đọc và kiểm tra Status NGOÀI transaction thì cả 2 request đồng thời đều vượt qua guard và ghi sổ cái 2 lần.
/// </summary>
public class DocumentConcurrencyTests
{
    private sealed class SerializedTransactionUnitOfWork : IUnitOfWork
    {
        private readonly SemaphoreSlim _txLock = new(1, 1);

        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            await _txLock.WaitAsync(cancellationToken);
            try
            {
                await operation(cancellationToken);
            }
            finally
            {
                _txLock.Release();
            }
        }

        public void Dispose() => _txLock.Dispose();
    }

    private sealed class StubApprovedSellerResolver : IApprovedSellerResolver
    {
        public Task<ECommerceWarehouse.Domain.Entities.Seller.Seller> RequireApprovedSellerAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ECommerceWarehouse.Domain.Entities.Seller.Seller
            {
                SellerId = 1,
                Status = ECommerceWarehouse.Domain.Enums.SellerStatus.Approved
            });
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

    private sealed class CountingLedger : IInventoryLedgerService
    {
        private int _increaseCalls;
        private int _adjustCalls;
        private int _dispatchCalls;
        private int _transferCalls;

        public int IncreaseCalls => _increaseCalls;
        public int AdjustCalls => _adjustCalls;
        public int DispatchCalls => _dispatchCalls;
        public int TransferCalls => _transferCalls;

        public async Task IncreaseOnHandAsync(long warehouseId, long locationId, long variantId, int quantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(25, cancellationToken);
            Interlocked.Increment(ref _increaseCalls);
        }

        public async Task AdjustOnHandAsync(long warehouseId, long locationId, long variantId, int deltaQuantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(25, cancellationToken);
            Interlocked.Increment(ref _adjustCalls);
        }

        public async Task DispatchReservedStockAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(25, cancellationToken);
            Interlocked.Increment(ref _dispatchCalls);
        }

        public async Task TransferAdjustmentAsync(long warehouseId, long sourceLocationId, long destinationLocationId, long variantId, int quantity, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(25, cancellationToken);
            Interlocked.Increment(ref _transferCalls);
        }

        public Task ReserveStockAtomicAsync(long inventoryId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseReservationAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PutawayAsync(PutawayRequestDto request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<InventoryItemDto>> GetInventoryAsync(InventoryQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<StockMovementDto>> GetStockMovementsAsync(StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubWarehouseRepo : IWarehouseRepository
    {
        public Task<PagedResult<WarehouseDto>> GetPagedAsync(WarehouseQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Warehouse?> GetByIdAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult<Warehouse?>(null);
        public Task<bool> WarehouseHasStockOrActiveReservationsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> SellerExistsAsync(long sellerId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task AddWarehouseAsync(Warehouse warehouse, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<List<WarehouseLocationDto>> GetLocationsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult<List<WarehouseLocationDto>>([]);
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(null);
        public Task<WarehouseLocation?> GetLocationForUpdateAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(null);
        public Task<bool> LocationHasStockAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> LocationCodeExistsAsync(long warehouseId, string locationCode, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddLocationAsync(WarehouseLocation location, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<(long WarehouseId, string WarehouseName, long LocationId)?> GetDefaultPlatformSellableLocationAsync(CancellationToken cancellationToken = default) => Task.FromResult<(long, string, long)?>(null);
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

    private sealed class ConcurrentReceiptRepo(InventoryReceipt entity) : IReceiptRepository
    {
        public Task<PagedResult<ReceiptDto>> GetPagedAsync(ReceiptQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public async Task<InventoryReceipt?> GetByIdWithDetailsAsync(long receiptId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return entity.ReceiptId == receiptId ? entity : null;
        }
        public Task<InventoryReceipt?> GetByIdWithDetailsForUpdateAsync(long receiptId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(receiptId, cancellationToken);
        public Task<ReceiptDto?> GetDtoByIdAsync(long receiptId, CancellationToken cancellationToken = default)
            => Task.FromResult<ReceiptDto?>(new ReceiptDto { ReceiptId = entity.ReceiptId, ReceiptCode = entity.ReceiptCode, Status = entity.Status, ReceiptType = entity.ReceiptType, WarehouseName = "Kho" });
        public Task<bool> VariantExistsAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<long?> GetVariantSellerIdAsync(long variantId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(1);
        public Task<bool> TransferExistsAsync(long transferId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> ReturnRequestExistsAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<List<ReceiptCatalogVariantOptionDto>> GetCatalogVariantOptionsAsync(string? search = null, long? sellerId = null, CancellationToken cancellationToken = default) => Task.FromResult(new List<ReceiptCatalogVariantOptionDto>());
        public Task AddAsync(InventoryReceipt receipt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Update(InventoryReceipt receipt) { }
    }

    private sealed class ConcurrentIssueRepo(InventoryIssue entity) : IInventoryIssueRepository
    {
        public Task<PagedResult<IssueDto>> GetPagedAsync(IssueQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public async Task<InventoryIssue?> GetByIdWithDetailsAsync(long issueId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return entity.IssueId == issueId ? entity : null;
        }
        public Task<InventoryIssue?> GetByIdWithDetailsForUpdateAsync(long issueId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(issueId, cancellationToken);
        public Task<IssueDto?> GetDtoByIdAsync(long issueId, CancellationToken cancellationToken = default)
            => Task.FromResult<IssueDto?>(new IssueDto { IssueId = entity.IssueId, IssueCode = entity.IssueCode, Status = entity.Status, IssueType = entity.IssueType, WarehouseName = "Kho" });
        public Task<bool> ExistsForSellerOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<List<InventoryIssue>> GetBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<InventoryIssue>>([]);
        public Task AddAsync(InventoryIssue issue, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ConcurrentTransferRepo(StockTransfer entity) : IStockTransferRepository
    {
        public Task<PagedResult<StockTransferListItemDto>> GetPagedAsync(StockTransferQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StockTransferDetailDto?> GetDetailDtoAsync(long transferId, CancellationToken cancellationToken = default)
            => Task.FromResult<StockTransferDetailDto?>(new StockTransferDetailDto { TransferId = entity.TransferId, TransferCode = entity.TransferCode, Status = entity.Status, SourceWarehouseName = "A", DestinationWarehouseName = "B" });
        public async Task<StockTransfer?> GetByIdWithDetailsAsync(long transferId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return entity.TransferId == transferId ? entity : null;
        }
        public Task<StockTransfer?> GetByIdWithDetailsForUpdateAsync(long transferId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(transferId, cancellationToken);
        public Task<bool> WarehouseExistsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<HashSet<long>> GetValidLocationIdsInWarehouseAsync(long warehouseId, IReadOnlyCollection<long> locationIds, CancellationToken cancellationToken = default) => Task.FromResult(locationIds.ToHashSet());
        public Task<HashSet<long>> GetValidVariantIdsAsync(IReadOnlyCollection<long> variantIds, CancellationToken cancellationToken = default) => Task.FromResult(variantIds.ToHashSet());
        public Task AddAsync(StockTransfer transfer, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ConcurrentStockCountRepo(StockCount entity) : IStockCountRepository
    {
        public Task<PagedResult<StockCountListItemDto>> GetPagedAsync(StockCountQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StockCountDetailDto?> GetDetailDtoAsync(long stockCountId, CancellationToken cancellationToken = default)
            => Task.FromResult<StockCountDetailDto?>(new StockCountDetailDto { StockCountId = entity.StockCountId, CountCode = entity.CountCode, Status = entity.Status, WarehouseName = "Kho" });
        public async Task<StockCount?> GetByIdWithDetailsAsync(long stockCountId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return entity.StockCountId == stockCountId ? entity : null;
        }
        public Task<StockCount?> GetByIdWithDetailsForUpdateAsync(long stockCountId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(stockCountId, cancellationToken);
        public Task<bool> WarehouseExistsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<HashSet<long>> GetValidLocationIdsInWarehouseAsync(long warehouseId, IReadOnlyCollection<long> locationIds, CancellationToken cancellationToken = default) => Task.FromResult(locationIds.ToHashSet());
        public Task<HashSet<long>> GetValidVariantIdsAsync(IReadOnlyCollection<long> variantIds, CancellationToken cancellationToken = default) => Task.FromResult(variantIds.ToHashSet());
        public Task<Dictionary<(long LocationId, long VariantId), int>> GetSystemQuantitiesAsync(long warehouseId, IReadOnlyCollection<(long LocationId, long VariantId)> pairs, CancellationToken cancellationToken = default)
            => Task.FromResult(entity.Details.ToDictionary(d => (d.LocationId, d.VariantId), d => d.SystemQuantity));
        public Task AddAsync(StockCount stockCount, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ConcurrentReturnRepo(ReturnRequest entity, WarehouseLocation returnZone) : IReturnRepository
    {
        public Task<SellerOrder?> GetSellerOrderForReturnAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<SellerOrder?> GetSellerOrderForReturnForUpdateAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<bool> IsSellerOrderSettledAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> GetAlreadyReturnedQuantityAsync(long orderItemId, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<PagedResult<ReturnRequestDto>> GetPagedAsync(ReturnQueryDto query, long? customerIdFilter = null, long? sellerIdFilter = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public async Task<ReturnRequest?> GetByIdWithDetailsAsync(long returnRequestId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return entity.ReturnRequestId == returnRequestId ? entity : null;
        }
        public Task<ReturnRequest?> GetByIdWithDetailsForUpdateAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(returnRequestId, cancellationToken);
        public Task<ReturnRequestDto?> GetDtoByIdAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult<ReturnRequestDto?>(new ReturnRequestDto { ReturnRequestId = entity.ReturnRequestId, RequestCode = entity.RequestCode, Status = entity.Status, OrderCode = "ORD", CustomerName = "C", Reason = "R" });
        public Task<WarehouseLocation?> GetReturnZoneLocationAsync(long warehouseId, long? preferredLocationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(returnZone);
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(returnZone);
        public Task AddAsync(ReturnRequest returnRequest, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ConcurrentRefundRepo(Refund entity, Payment payment) : IRefundRepository
    {
        public Task<PagedResult<RefundDto>> GetPagedAsync(RefundQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public async Task<Refund?> GetByIdWithDetailsAsync(long refundId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return entity.RefundId == refundId ? entity : null;
        }
        public Task<Refund?> GetByIdWithDetailsForUpdateAsync(long refundId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(refundId, cancellationToken);
        public Task<RefundDto?> GetDtoByIdAsync(long refundId, CancellationToken cancellationToken = default)
            => Task.FromResult<RefundDto?>(new RefundDto { RefundId = entity.RefundId, RefundStatus = entity.RefundStatus, Amount = entity.Amount, OrderCode = "ORD" });
        public async Task<Payment?> GetPaymentForUpdateAsync(long paymentId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(25, cancellationToken);
            return payment.PaymentId == paymentId ? payment : null;
        }
        public Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(long paymentId, CancellationToken cancellationToken = default)
            => Task.FromResult(entity.RefundStatus == RefundStatuses.Rejected ? 0m : entity.Amount);
        public Task<decimal> GetTotalCompletedRefundsForPaymentAsync(long paymentId, long? excludeRefundId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(entity.RefundStatus == RefundStatuses.Completed && (!excludeRefundId.HasValue || entity.RefundId != excludeRefundId.Value) ? entity.Amount : 0m);
        public Task<bool> IsSellerOrderFullyReturnedAsync(long sellerOrderId, long completingReturnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public Task<bool> ExistsForReturnRequestAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Refund refund, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static async Task<(int Succeeded, List<BusinessException> Conflicts)> RunRaceAsync(Func<Task> action1, Func<Task> action2)
    {
        var succeeded = 0;
        var conflicts = new List<BusinessException>();
        var gate = new object();

        async Task RunOne(Func<Task> act)
        {
            try
            {
                await act();
                Interlocked.Increment(ref succeeded);
            }
            catch (BusinessException ex) when (ex.HttpStatus == 409)
            {
                lock (gate) conflicts.Add(ex);
            }
        }

        await Task.WhenAll(RunOne(action1), RunOne(action2));
        return (succeeded, conflicts);
    }

    [Fact]
    public async Task ReceiptService_ConcurrentConfirm_AllowsOnlyOneAndIncreasesInventoryOnce()
    {
        var receipt = new InventoryReceipt
        {
            ReceiptId = 1,
            WarehouseId = 1,
            ReceiptCode = "PN-RACE-1",
            ReceiptType = ReceiptTypes.SellerInbound,
            Status = ReceiptStatuses.Draft,
            CreatedBy = 10,
            Details = [new ReceiptDetail { ReceiptDetailId = 1, WarehouseId = 1, LocationId = 10, VariantId = 100, Quantity = 5 }]
        };
        var ledger = new CountingLedger();
        using var uow = new SerializedTransactionUnitOfWork();
        var service = new ReceiptService(
            new ConcurrentReceiptRepo(receipt),
            new StubWarehouseRepo(),
            ledger,
            uow,
            new StubActor(20, RoleNames.WarehouseManager),
            new ReceiptQueryValidator(),
            new CreateReceiptRequestValidator());

        var (succeeded, conflicts) = await RunRaceAsync(
            () => service.ConfirmReceiptAsync(1),
            () => service.ConfirmReceiptAsync(1));

        Assert.Equal(1, succeeded);
        Assert.Single(conflicts);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, conflicts[0].Code);
        Assert.Equal(1, ledger.IncreaseCalls);
    }

    [Fact]
    public async Task IssueService_ConcurrentDispatch_AllowsOnlyOneAndDispatchesInventoryOnce()
    {
        var order = new Order { OrderId = 1, OrderCode = "ORD-R1", OrderStatus = OrderStatuses.Processing };
        var so = new SellerOrder { SellerOrderId = 1, OrderId = 1, SellerId = 5, Status = SellerOrderStatuses.ReadyToShip, Order = order };
        order.SellerOrders.Add(so);
        var issue = new InventoryIssue
        {
            IssueId = 1,
            WarehouseId = 1,
            SellerOrderId = 1,
            SellerOrder = so,
            IssueCode = "PX-RACE-1",
            IssueType = IssueTypes.OrderFulfillment,
            Status = IssueStatuses.Packed,
            CreatedBy = 10,
            Details =
            [
                new IssueDetail
                {
                    IssueDetailId = 1,
                    WarehouseId = 1,
                    LocationId = 3,
                    VariantId = 101,
                    Quantity = 2,
                    PickedQuantity = 2,
                    ReservationId = 99,
                    Reservation = new StockReservation { ReservationId = 99, LocationId = 3, VariantId = 101, Quantity = 2, Status = ReservationStatuses.Active }
                }
            ]
        };
        var ledger = new CountingLedger();
        using var uow = new SerializedTransactionUnitOfWork();
        var service = new IssueService(
            new ConcurrentIssueRepo(issue),
            new StubOrderRepo(),
            ledger,
            uow,
            new StubActor(20, RoleNames.WarehouseStaff),
            new IssueQueryValidator(),
            new ScanIssueLineRequestValidator());

        var (succeeded, conflicts) = await RunRaceAsync(
            () => service.DispatchAsync(1),
            () => service.DispatchAsync(1));

        Assert.Equal(1, succeeded);
        Assert.Single(conflicts);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, conflicts[0].Code);
        Assert.Equal(1, ledger.DispatchCalls);
    }

    [Fact]
    public async Task StockTransferService_ConcurrentDispatch_AllowsOnlyOneAndAdjustsInventoryOnce()
    {
        var transfer = new StockTransfer
        {
            TransferId = 1,
            SourceWarehouseId = 1,
            DestinationWarehouseId = 2,
            TransferCode = "TRF-RACE-1",
            Status = StockTransferStatuses.Approved,
            CreatedBy = 10,
            ApprovedBy = 11,
            Details = [new StockTransferDetail { TransferDetailId = 1, VariantId = 100, SourceLocationId = 10, DestinationLocationId = 20, Quantity = 5 }]
        };
        var ledger = new CountingLedger();
        using var uow = new SerializedTransactionUnitOfWork();
        var service = new StockTransferService(
            new ConcurrentTransferRepo(transfer),
            ledger,
            uow,
            new StubActor(20, RoleNames.WarehouseStaff),
            new CreateStockTransferRequestValidator(),
            new ReceiveStockTransferRequestValidator());

        var (succeeded, conflicts) = await RunRaceAsync(
            () => service.DispatchAsync(1),
            () => service.DispatchAsync(1));

        Assert.Equal(1, succeeded);
        Assert.Single(conflicts);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, conflicts[0].Code);
        Assert.Equal(1, ledger.AdjustCalls);
    }

    [Fact]
    public async Task StockCountService_ConcurrentApprove_AllowsOnlyOneAndAdjustsInventoryOnce()
    {
        var count = new StockCount
        {
            StockCountId = 1,
            WarehouseId = 1,
            CountCode = "KK-RACE-1",
            Status = StockCountStatuses.PendingApproval,
            CreatedBy = 10,
            Details = [new StockCountDetail { StockCountDetailId = 1, LocationId = 10, VariantId = 100, SystemQuantity = 20, CountedQuantity = 17 }]
        };
        var ledger = new CountingLedger();
        using var uow = new SerializedTransactionUnitOfWork();
        var service = new StockCountService(
            new ConcurrentStockCountRepo(count),
            ledger,
            uow,
            new StubActor(20, RoleNames.WarehouseManager),
            new CreateStockCountRequestValidator(),
            new RecordStockCountRequestValidator());

        var (succeeded, conflicts) = await RunRaceAsync(
            () => service.ApproveAsync(1),
            () => service.ApproveAsync(1));

        Assert.Equal(1, succeeded);
        Assert.Single(conflicts);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, conflicts[0].Code);
        Assert.Equal(1, ledger.AdjustCalls);
    }

    [Fact]
    public async Task ReturnService_ConcurrentReceive_AllowsOnlyOneAndRestocksOnce()
    {
        var order = new Order { OrderId = 1, OrderCode = "ORD-RET-1", OrderStatus = OrderStatuses.Completed };
        var so = new SellerOrder { SellerOrderId = 1, OrderId = 1, SellerId = 5, WarehouseId = 1, Status = SellerOrderStatuses.Delivered, Order = order };
        var rr = new ReturnRequest
        {
            ReturnRequestId = 1,
            SellerOrderId = 1,
            SellerOrder = so,
            CustomerId = 100,
            RequestCode = "RT-RACE-1",
            Status = ReturnStatuses.Approved,
            Reason = "Hàng lỗi",
            Items =
            [
                new ReturnRequestItem
                {
                    ReturnItemId = 1,
                    OrderItemId = 10,
                    Quantity = 2,
                    OrderItem = new OrderItem { OrderItemId = 10, VariantId = 101, UnitPrice = 50_000m, Quantity = 2 }
                }
            ]
        };
        var returnZone = new WarehouseLocation { LocationId = 99, WarehouseId = 1, LocationCode = "RET-01", StorageType = StorageTypes.Returns, IsActive = true };
        var payment = new Payment { PaymentId = 1, OrderId = 1, Amount = 100_000m, PaymentStatus = PaymentStatuses.Paid };
        var dummyRefund = new Refund { RefundId = 999, PaymentId = 1, Amount = 0m, RefundStatus = RefundStatuses.Pending };

        var ledger = new CountingLedger();
        using var uow = new SerializedTransactionUnitOfWork();
        var service = new ReturnService(
            new ConcurrentReturnRepo(rr, returnZone),
            new ConcurrentRefundRepo(dummyRefund, payment),
            ledger,
            new StubApprovedSellerResolver(),
            uow,
            new StubActor(20, RoleNames.WarehouseStaff),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator());

        var (succeeded, conflicts) = await RunRaceAsync(
            () => service.ReceiveAsync(1, null),
            () => service.ReceiveAsync(1, null));

        Assert.Equal(1, succeeded);
        Assert.Single(conflicts);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, conflicts[0].Code);
        Assert.Equal(1, ledger.IncreaseCalls);
    }

    [Fact]
    public async Task RefundService_ConcurrentCompleteAndReject_AllowsOnlyOneTransition()
    {
        var payment = new Payment { PaymentId = 10, OrderId = 1, Amount = 200_000m, PaymentStatus = PaymentStatuses.Paid };
        var refund = new Refund
        {
            RefundId = 1,
            PaymentId = 10,
            Amount = 200_000m,
            RefundStatus = RefundStatuses.Approved
        };
        using var uow = new SerializedTransactionUnitOfWork();
        var service = new RefundService(
            new ConcurrentRefundRepo(refund, payment),
            uow,
            new StubActor(1, RoleNames.Admin),
            new RefundQueryValidator(),
            new RejectRefundRequestValidator());

        var (succeeded, conflicts) = await RunRaceAsync(
            () => service.CompleteAsync(1),
            () => service.RejectAsync(1, new RejectRefundRequestDto { Reason = "Từ chối đồng thời" }));

        Assert.Equal(1, succeeded);
        Assert.Single(conflicts);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, conflicts[0].Code);
    }
}
