using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm H2: BUG-H03 (Idempotency đồng thời, retry nhân đôi SellerOrders, CartItemIds thiếu)
/// và BUG-H07 (Race condition Cancel/Pay, thanh toán đơn quá hạn, spam Payment Pending).
/// </summary>
public class OrderPaymentHighBugsTests
{
    private sealed class ConfigurableUnitOfWork : IUnitOfWork
    {
        private readonly SemaphoreSlim _txLock = new(1, 1);
        public bool SimulateRetryOnce { get; set; }
        public Func<Task>? OnSaveChanges { get; set; }
        private bool _retried;

        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();

        public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (OnSaveChanges != null) await OnSaveChanges();
            return 1;
        }

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            await _txLock.WaitAsync(cancellationToken);
            try
            {
                if (SimulateRetryOnce && !_retried)
                {
                    _retried = true;
                    try
                    {
                        await operation(cancellationToken);
                    }
                    catch
                    {
                        // ignore
                    }
                    // Simulate EF Core EnableRetryOnFailure re-invoking the lambda on transient failure
                }

                await operation(cancellationToken);
            }
            finally
            {
                _txLock.Release();
            }
        }

        public void Dispose() => _txLock.Dispose();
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

    private sealed class NoopLedger : IInventoryLedgerService
    {
        public Task IncreaseOnHandAsync(long warehouseId, long locationId, long variantId, int quantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AdjustOnHandAsync(long warehouseId, long locationId, long variantId, int deltaQuantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReserveStockAtomicAsync(long inventoryId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseReservationAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DispatchReservedStockAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TransferAdjustmentAsync(long warehouseId, long sourceLocationId, long destinationLocationId, long variantId, int quantity, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PutawayAsync(PutawayRequestDto request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<InventoryItemDto>> GetInventoryAsync(InventoryQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<StockMovementDto>> GetStockMovementsAsync(StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class InMemoryOrderRepo : IOrderRepository
    {
        public List<UserAddress> Addresses { get; } = [];
        public List<CartItem> CartItems { get; } = [];
        public List<Inventory> Inventories { get; } = [];
        public List<Order> Orders { get; } = [];
        public int GetOrderForUpdateDelayMs { get; set; }
        private long _nextOrderId = 1;
        private long _nextPaymentId = 1;

        public Task<Order?> GetByIdempotencyKeyAsync(long customerId, string idempotencyKey, CancellationToken cancellationToken = default)
            => Task.FromResult(Orders.FirstOrDefault(o => o.CustomerId == customerId && o.IdempotencyKey == idempotencyKey));

        public Task<UserAddress?> GetCustomerAddressAsync(long customerId, long addressId, CancellationToken cancellationToken = default)
            => Task.FromResult(Addresses.FirstOrDefault(a => a.UserId == customerId && a.AddressId == addressId));

        public Task<List<CartItem>> GetCartItemsForCheckoutAsync(long customerId, IReadOnlyCollection<long>? cartItemIds, CancellationToken cancellationToken = default)
        {
            var q = CartItems.Where(ci => ci.Cart.UserId == customerId);
            if (cartItemIds is { Count: > 0 })
            {
                q = q.Where(ci => cartItemIds.Contains(ci.CartItemId));
            }
            return Task.FromResult(q.ToList());
        }

        public Task<List<Inventory>> GetSellablePlatformInventoriesAsync(long variantId, CancellationToken cancellationToken = default)
            => Task.FromResult(Inventories.Where(i => i.VariantId == variantId).ToList());

        public Task AddOrderAsync(Order order, CancellationToken cancellationToken = default)
        {
            order.OrderId = _nextOrderId++;
            long soId = order.OrderId * 100;
            long oiId = order.OrderId * 1000;
            foreach (var so in order.SellerOrders)
            {
                so.SellerOrderId = ++soId;
                so.OrderId = order.OrderId;
                foreach (var item in so.Items)
                {
                    item.OrderItemId = ++oiId;
                    item.SellerOrderId = so.SellerOrderId;
                }
            }
            Orders.Add(order);
            return Task.CompletedTask;
        }

        public Task AddStockReservationAsync(StockReservation reservation, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStatusHistoryAsync(OrderStatusHistory history, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task AddPaymentAsync(Payment payment, CancellationToken cancellationToken = default)
        {
            payment.PaymentId = _nextPaymentId++;
            var order = Orders.FirstOrDefault(o => o.OrderId == payment.OrderId);
            order?.Payments.Add(payment);
            return Task.CompletedTask;
        }

        public void RemoveCartItems(IEnumerable<CartItem> items) { }
        public Task<PagedResult<OrderListItemDto>> GetCustomerOrdersPagedAsync(long customerId, OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public Task<OrderDetailDto?> GetOrderDetailForCustomerAsync(long customerId, long orderId, CancellationToken cancellationToken = default)
        {
            var o = Orders.FirstOrDefault(x => x.OrderId == orderId && x.CustomerId == customerId);
            if (o == null) return Task.FromResult<OrderDetailDto?>(null);
            return Task.FromResult<OrderDetailDto?>(new OrderDetailDto
            {
                OrderId = o.OrderId,
                OrderCode = o.OrderCode,
                IdempotencyKey = o.IdempotencyKey,
                OrderStatus = o.OrderStatus,
                TotalAmount = o.TotalAmount,
                SellerOrders = o.SellerOrders.Select(so => new OrderSellerOrderDto
                {
                    SellerOrderId = so.SellerOrderId,
                    SellerId = so.SellerId,
                    Status = so.Status,
                    Subtotal = so.Subtotal
                }).ToList(),
                Payments = o.Payments.Select(p => new PaymentDto
                {
                    PaymentId = p.PaymentId,
                    OrderId = p.OrderId,
                    PaymentMethod = p.PaymentMethod,
                    Amount = p.Amount,
                    PaymentStatus = p.PaymentStatus,
                    TransactionCode = p.TransactionCode,
                    PaidAt = p.PaidAt,
                    CreatedAt = p.CreatedAt
                }).ToList()
            });
        }

        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersPagedAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetAdminOrderDetailAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public async Task<Order?> GetOrderWithDetailsForUpdateAsync(long orderId, CancellationToken cancellationToken = default)
        {
            if (GetOrderForUpdateDelayMs > 0) await Task.Delay(GetOrderForUpdateDelayMs, cancellationToken);
            return Orders.FirstOrDefault(o => o.OrderId == orderId);
        }

        public Task<List<StockReservation>> GetActiveReservationsByOrderItemsAsync(IReadOnlyCollection<long> orderItemIds, CancellationToken cancellationToken = default)
            => Task.FromResult<List<StockReservation>>([]);
        public Task<PagedResult<SellerOrderListItemDto>> GetSellerOrdersPagedAsync(long sellerId, SellerOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderDetailDto?> GetSellerOrderDetailAsync(long sellerId, long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrder?> GetSellerOrderWithOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Order>> GetExpiredPendingOrdersAsync(DateTime utcNow, CancellationToken cancellationToken = default)
            => Task.FromResult(Orders.Where(o => o.OrderStatus == OrderStatuses.PendingPayment && o.ExpiresAt != null && o.ExpiresAt < utcNow).ToList());
        public Task<OrderStatusCountsDto> GetCustomerOrderStatusCountsAsync(long customerId, CancellationToken cancellationToken = default)
            => Task.FromResult(new OrderStatusCountsDto());
        public Task<SellerOrderStatusCountsDto> GetSellerOrderStatusCountsAsync(long sellerId, CancellationToken cancellationToken = default)
            => Task.FromResult(new SellerOrderStatusCountsDto());
        public Task<List<SellerOrder>> GetDeliveredSellerOrdersOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
            => Task.FromResult<List<SellerOrder>>([]);
        public Task<List<InventoryIssue>> GetUnDispatchedIssuesBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default)
            => Task.FromResult<List<InventoryIssue>>([]);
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

    private sealed class StubIssueRepo : IInventoryIssueRepository
    {
        public Task<PagedResult<IssueDto>> GetPagedAsync(IssueQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsForUpdateAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IssueDto?> GetDtoByIdAsync(long issueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsForSellerOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<List<InventoryIssue>> GetBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<InventoryIssue>>([]);
        public Task AddAsync(InventoryIssue issue, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static (OrderService Service, InMemoryOrderRepo Repo, ConfigurableUnitOfWork Uow) CreateSut()
    {
        var repo = new InMemoryOrderRepo();
        repo.Addresses.Add(new UserAddress
        {
            AddressId = 1,
            UserId = 100,
            RecipientName = "Test",
            PhoneNumber = "0912345678",
            Province = "HN",
            District = "CG",
            Ward = "DV",
            StreetAddress = "1 XT"
        });
        var uow = new ConfigurableUnitOfWork();
        var service = new OrderService(
            repo,
            new StubRefundRepo(),
            new StubIssueRepo(),
            new NoopLedger(),
            uow,
            new StubActor(100, RoleNames.Customer),
            new CheckoutRequestValidator(),
            new CancelOrderRequestValidator(),
            new OrderQueryValidator(),
            new CreatePaymentRequestValidator());
        return (service, repo, uow);
    }

    private static CartItem BuildCartItem(long cartItemId, long userId, long sellerId, long variantId, decimal price, int qty)
    {
        var seller = new Seller { SellerId = sellerId, BusinessName = $"Shop {sellerId}", Status = SellerStatus.Approved };
        var shop = new Shop { ShopId = sellerId * 10, SellerId = sellerId, ShopName = $"Shop {sellerId}", IsActive = true, Seller = seller };
        var product = new Product { ProductId = variantId, ShopId = shop.ShopId, ProductName = $"SP {variantId}", ProductStatus = ProductStatus.Active, Shop = shop };
        var variant = new ProductVariant { VariantId = variantId, ProductId = product.ProductId, VariantName = "Default", SKU = $"SKU-{variantId}", Price = price, IsActive = true, Product = product };

        return new CartItem
        {
            CartItemId = cartItemId,
            CartId = 1,
            VariantId = variantId,
            Quantity = qty,
            Cart = new Cart { CartId = 1, UserId = userId },
            Variant = variant
        };
    }

    // ==================== BUG-H03 ====================

    [Fact]
    public async Task CheckoutAsync_MissingRequestedCartItemId_Throws404NotFound()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;
        repo.CartItems.Add(BuildCartItem(1, 100, 1, 101, 100_000m, 1));
        repo.Inventories.Add(new Inventory { InventoryId = 1, WarehouseId = 1, LocationId = 1, VariantId = 101, QuantityOnHand = 10, QuantityReserved = 0 });

        await Assert.ThrowsAsync<NotFoundException>(() => service.CheckoutAsync("idem-missing-cart", new CheckoutRequestDto
        {
            AddressId = 1,
            PaymentMethod = PaymentMethods.COD,
            CartItemIds = [1, 99999]
        }));
        Assert.Empty(repo.Orders);
    }

    [Fact]
    public async Task CheckoutAsync_TransactionRetry_DoesNotDuplicateSellerOrders()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;
        uow.SimulateRetryOnce = true;

        repo.CartItems.Add(BuildCartItem(1, 100, 1, 101, 100_000m, 1));
        repo.Inventories.Add(new Inventory { InventoryId = 1, WarehouseId = 1, LocationId = 1, VariantId = 101, QuantityOnHand = 10, QuantityReserved = 0 });

        var detail = await service.CheckoutAsync("idem-retry-01", new CheckoutRequestDto
        {
            AddressId = 1,
            PaymentMethod = PaymentMethods.COD
        });

        Assert.Single(detail.SellerOrders);
    }

    [Fact]
    public async Task CheckoutAsync_ConcurrentDuplicateIdempotencyKey_ReturnsExistingOrderInsteadOf500()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;

        repo.CartItems.Add(BuildCartItem(1, 100, 1, 101, 100_000m, 1));
        repo.Inventories.Add(new Inventory { InventoryId = 1, WarehouseId = 1, LocationId = 1, VariantId = 101, QuantityOnHand = 10, QuantityReserved = 0 });

        // Giả lập request song song khác vừa chèn đơn có cùng Idempotency-Key trước lúc SaveChangesAsync
        uow.OnSaveChanges = () =>
        {
            repo.Orders.Clear();
            repo.Orders.Add(new Order
            {
                OrderId = 777,
                CustomerId = 100,
                OrderCode = "ORD-WINNER-777",
                IdempotencyKey = "idem-race-key",
                OrderStatus = OrderStatuses.Confirmed,
                TotalAmount = 100_000m
            });
            throw new DbUpdateException("Duplicate entry '100-idem-race-key' for key 'Orders.UQ_Orders_Customer_Idempotency'");
        };

        var detail = await service.CheckoutAsync("idem-race-key", new CheckoutRequestDto
        {
            AddressId = 1,
            PaymentMethod = PaymentMethods.COD
        });

        Assert.Equal(777, detail.OrderId);
        Assert.Equal("ORD-WINNER-777", detail.OrderCode);
    }

    // ==================== BUG-H07 ====================

    [Fact]
    public async Task CreateCodPaymentAsync_ExpiredPendingOrder_Throws409OrderExpired()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;

        repo.Orders.Add(new Order
        {
            OrderId = 50,
            CustomerId = 100,
            OrderCode = "ORD-EXP-50",
            TotalAmount = 150_000m,
            OrderStatus = OrderStatuses.PendingPayment,
            ExpiresAt = DateTime.UtcNow.AddMinutes(-5)
        });

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateCodPaymentAsync(50, new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.COD }));

        Assert.Equal(ErrorCodes.OrderExpired, ex.Code);
        Assert.Equal(409, ex.HttpStatus);
    }

    [Fact]
    public async Task CreateCodPaymentAsync_DuplicateOnlinePendingPayment_DoesNotSpamMultipleRows()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;

        var order = new Order
        {
            OrderId = 51,
            CustomerId = 100,
            OrderCode = "ORD-ONLINE-51",
            TotalAmount = 150_000m,
            OrderStatus = OrderStatuses.PendingPayment,
            ExpiresAt = DateTime.UtcNow.AddMinutes(10),
            Payments =
            [
                new Payment
                {
                    PaymentId = 501,
                    OrderId = 51,
                    PaymentMethod = PaymentMethods.BankTransfer,
                    Amount = 150_000m,
                    PaymentStatus = PaymentStatuses.Pending,
                    CreatedAt = DateTime.UtcNow.AddMinutes(-1)
                }
            ]
        };
        repo.Orders.Add(order);

        var p1 = await service.CreateCodPaymentAsync(51, new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.BankTransfer });
        var p2 = await service.CreateCodPaymentAsync(51, new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.BankTransfer });

        Assert.Equal(501, p1.PaymentId);
        Assert.Equal(501, p2.PaymentId);
        Assert.Single(order.Payments, p => p.PaymentStatus == PaymentStatuses.Pending);
    }

    [Fact]
    public async Task ProcessPaymentCallbackAsync_ConfirmsOrderAndIsIdempotentOnReplay()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;

        var order = new Order
        {
            OrderId = 53,
            CustomerId = 100,
            OrderCode = "ORD-CB-53",
            TotalAmount = 300_000m,
            OrderStatus = OrderStatuses.PendingPayment,
            ExpiresAt = DateTime.UtcNow.AddMinutes(10),
            Payments =
            [
                new Payment
                {
                    PaymentId = 531,
                    OrderId = 53,
                    PaymentMethod = PaymentMethods.BankTransfer,
                    Amount = 300_000m,
                    PaymentStatus = PaymentStatuses.Pending,
                    CreatedAt = DateTime.UtcNow.AddMinutes(-1)
                }
            ]
        };
        repo.Orders.Add(order);

        var cb1 = await service.ProcessPaymentCallbackAsync("sandbox-vnpay", new PaymentCallbackRequestDto
        {
            OrderId = 53,
            TransactionCode = "VNP-TX-001",
            Success = true
        });

        Assert.Equal(PaymentStatuses.Paid, cb1.PaymentStatus);
        Assert.Equal("VNP-TX-001", cb1.TransactionCode);
        Assert.NotNull(cb1.PaidAt);
        Assert.Equal(OrderStatuses.Confirmed, order.OrderStatus);
        Assert.Null(order.ExpiresAt);

        // Replay callback -> trả lại kết quả Paid idempotent, không lỗi
        var cb2 = await service.ProcessPaymentCallbackAsync("sandbox-vnpay", new PaymentCallbackRequestDto
        {
            OrderId = 53,
            TransactionCode = "VNP-TX-001",
            Success = true
        });
        Assert.Equal(531, cb2.PaymentId);
        Assert.Equal(PaymentStatuses.Paid, cb2.PaymentStatus);
    }

    [Fact]
    public async Task CancelAndPayConcurrent_AllowsOnlyOneTransition()
    {
        var (service, repo, uow) = CreateSut();
        using var _ = uow;
        repo.GetOrderForUpdateDelayMs = 30;

        var order = new Order
        {
            OrderId = 52,
            CustomerId = 100,
            OrderCode = "ORD-RACE-52",
            TotalAmount = 200_000m,
            OrderStatus = OrderStatuses.PendingPayment,
            ExpiresAt = DateTime.UtcNow.AddMinutes(10),
            SellerOrders = [new SellerOrder { SellerOrderId = 520, OrderId = 52, SellerId = 1, Subtotal = 200_000m, Status = SellerOrderStatuses.Pending }]
        };
        repo.Orders.Add(order);

        var succeeded = 0;
        var conflicts = 0;

        async Task RunAction(Func<Task> act)
        {
            try
            {
                await act();
                Interlocked.Increment(ref succeeded);
            }
            catch (BusinessException ex) when (ex.HttpStatus == 409)
            {
                Interlocked.Increment(ref conflicts);
            }
        }

        await Task.WhenAll(
            RunAction(() => service.CancelMyOrderAsync(52, new CancelOrderRequestDto { Reason = "Hủy đồng thời" })),
            RunAction(() => service.CreateCodPaymentAsync(52, new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.COD })));

        if (order.OrderStatus == OrderStatuses.Cancelled)
        {
            Assert.DoesNotContain(order.Payments, p => p.PaymentMethod == PaymentMethods.COD && p.PaymentStatus == PaymentStatuses.Pending && p.CreatedAt >= order.CancelledAt);
            Assert.Equal(1, succeeded);
            Assert.Equal(1, conflicts);
        }
        else
        {
            Assert.Equal(OrderStatuses.Confirmed, order.OrderStatus);
            Assert.Equal(1, succeeded);
        }
    }
}
