using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Warehouse;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử đơn vị cho Nhóm H3:
/// - BUG-H05: Trả hàng trên Payment PartiallyRefunded vẫn sinh Refund.
/// - BUG-H06: CompleteAsync chỉ đánh dấu Refunded khi tổng Completed >= Paid; partial return giữ SellerOrder = Delivered.
/// - BUG-H10: User dual-role Customer + Seller xem được yêu cầu trả hàng mình mua.
/// </summary>
public class ReturnRefundHighBugsTests
{
    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
        public void Dispose() { }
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

    private sealed class StubActor(long userId, long? sellerId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => sellerId;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult(sellerId);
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

    private sealed class InMemoryReturnRepo : IReturnRepository
    {
        public List<ReturnRequest> ReturnRequests { get; } = [];
        public List<WarehouseLocation> Locations { get; } = [];

        public Task<SellerOrder?> GetSellerOrderForReturnAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<SellerOrder?> GetSellerOrderForReturnForUpdateAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<bool> IsSellerOrderSettledAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> GetAlreadyReturnedQuantityAsync(long orderItemId, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<PagedResult<ReturnRequestDto>> GetPagedAsync(ReturnQueryDto query, long? customerIdFilter = null, long? sellerIdFilter = null, CancellationToken cancellationToken = default)
        {
            var q = ReturnRequests.AsEnumerable();
            if (customerIdFilter.HasValue && sellerIdFilter.HasValue)
            {
                q = q.Where(r => r.CustomerId == customerIdFilter.Value || r.SellerOrder.SellerId == sellerIdFilter.Value);
            }
            else if (customerIdFilter.HasValue)
            {
                q = q.Where(r => r.CustomerId == customerIdFilter.Value);
            }
            else if (sellerIdFilter.HasValue)
            {
                q = q.Where(r => r.SellerOrder.SellerId == sellerIdFilter.Value);
            }

            var items = q.Select(r => new ReturnRequestDto
            {
                ReturnRequestId = r.ReturnRequestId,
                RequestCode = r.RequestCode,
                SellerOrderId = r.SellerOrderId,
                CustomerId = r.CustomerId,
                SellerId = r.SellerOrder.SellerId,
                Status = r.Status
            }).ToList();

            return Task.FromResult(PagedResult<ReturnRequestDto>.Create(items, 1, 20, items.Count));
        }

        public Task<ReturnRequest?> GetByIdWithDetailsAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult(ReturnRequests.FirstOrDefault(r => r.ReturnRequestId == returnRequestId));
        public Task<ReturnRequest?> GetByIdWithDetailsForUpdateAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(returnRequestId, cancellationToken);

        public Task<ReturnRequestDto?> GetDtoByIdAsync(long returnRequestId, CancellationToken cancellationToken = default)
        {
            var r = ReturnRequests.FirstOrDefault(x => x.ReturnRequestId == returnRequestId);
            if (r == null) return Task.FromResult<ReturnRequestDto?>(null);
            return Task.FromResult<ReturnRequestDto?>(new ReturnRequestDto
            {
                ReturnRequestId = r.ReturnRequestId,
                RequestCode = r.RequestCode,
                SellerOrderId = r.SellerOrderId,
                CustomerId = r.CustomerId,
                SellerId = r.SellerOrder.SellerId,
                Status = r.Status
            });
        }

        public Task<WarehouseLocation?> GetReturnZoneLocationAsync(long warehouseId, long? preferredLocationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Locations.FirstOrDefault(l => l.WarehouseId == warehouseId && l.StorageType == StorageTypes.Returns));
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Locations.FirstOrDefault(l => l.LocationId == locationId));
        public Task AddAsync(ReturnRequest returnRequest, CancellationToken cancellationToken = default)
        {
            ReturnRequests.Add(returnRequest);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryRefundRepo : IRefundRepository
    {
        public List<Payment> Payments { get; } = [];
        public List<Refund> Refunds { get; } = [];

        public Task<PagedResult<RefundDto>> GetPagedAsync(RefundQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsAsync(long refundId, CancellationToken cancellationToken = default)
            => Task.FromResult(Refunds.FirstOrDefault(r => r.RefundId == refundId));
        public Task<Refund?> GetByIdWithDetailsForUpdateAsync(long refundId, CancellationToken cancellationToken = default)
            => GetByIdWithDetailsAsync(refundId, cancellationToken);
        public Task<RefundDto?> GetDtoByIdAsync(long refundId, CancellationToken cancellationToken = default)
        {
            var r = Refunds.FirstOrDefault(x => x.RefundId == refundId);
            if (r == null) return Task.FromResult<RefundDto?>(null);
            return Task.FromResult<RefundDto?>(new RefundDto
            {
                RefundId = r.RefundId,
                PaymentId = r.PaymentId,
                Amount = r.Amount,
                RefundStatus = r.RefundStatus
            });
        }
        public Task<Payment?> GetPaymentForUpdateAsync(long paymentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Payments.FirstOrDefault(p => p.PaymentId == paymentId));
        public Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(long paymentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Refunds.Where(r => r.PaymentId == paymentId && r.RefundStatus != RefundStatuses.Rejected).Sum(r => r.Amount));
        public Task<decimal> GetTotalCompletedRefundsForPaymentAsync(long paymentId, long? excludeRefundId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Refunds.Where(r => r.PaymentId == paymentId && r.RefundStatus == RefundStatuses.Completed && (!excludeRefundId.HasValue || r.RefundId != excludeRefundId.Value)).Sum(r => r.Amount));
        public Task<bool> IsSellerOrderFullyReturnedAsync(long sellerOrderId, long completingReturnRequestId, CancellationToken cancellationToken = default)
        {
            var so = Refunds.Select(r => r.ReturnRequest?.SellerOrder).FirstOrDefault(s => s?.SellerOrderId == sellerOrderId);
            if (so == null || so.Items.Count == 0) return Task.FromResult(true);
            var ordered = so.Items.Sum(i => i.Quantity);
            var returned = so.ReturnRequests
                .Where(rr => rr.Status == ReturnStatuses.Completed || rr.ReturnRequestId == completingReturnRequestId)
                .SelectMany(rr => rr.Items)
                .Sum(i => i.Quantity);
            return Task.FromResult(returned >= ordered);
        }
        public Task<bool> ExistsForReturnRequestAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult(Refunds.Any(r => r.ReturnRequestId == returnRequestId && r.RefundStatus != RefundStatuses.Rejected));
        public Task AddAsync(Refund refund, CancellationToken cancellationToken = default)
        {
            refund.RefundId = Refunds.Count + 1;
            Refunds.Add(refund);
            return Task.CompletedTask;
        }
    }

    // ==================== BUG-H05 ====================

    [Fact]
    public async Task ReturnService_InspectItemAsync_OnPartiallyRefundedPayment_StillCreatesRefund()
    {
        var returnRepo = new InMemoryReturnRepo();
        var refundRepo = new InMemoryRefundRepo();

        returnRepo.Locations.AddRange([
            new WarehouseLocation { LocationId = 10, WarehouseId = 1, LocationCode = "RET-1", StorageType = StorageTypes.Returns, IsSellable = false, IsActive = true },
            new WarehouseLocation { LocationId = 11, WarehouseId = 1, LocationCode = "A-01", StorageType = StorageTypes.Standard, IsSellable = true, IsActive = true }
        ]);

        var payment = new Payment
        {
            PaymentId = 100,
            OrderId = 1,
            PaymentMethod = PaymentMethods.BankTransfer,
            Amount = 1_000_000m,
            PaymentStatus = PaymentStatuses.PartiallyRefunded
        };
        refundRepo.Payments.Add(payment);
        refundRepo.Refunds.Add(new Refund
        {
            RefundId = 1,
            PaymentId = 100,
            SellerOrderId = 11,
            Amount = 400_000m,
            RefundStatus = RefundStatuses.Completed
        });

        var order = new Order { OrderId = 1, OrderCode = "ORD-MULTI", Payments = [payment] };
        var so2 = new SellerOrder { SellerOrderId = 12, OrderId = 1, SellerId = 2, WarehouseId = 1, Status = SellerOrderStatuses.Delivered, Order = order };
        var rr = new ReturnRequest
        {
            ReturnRequestId = 20,
            RequestCode = "RT-20",
            SellerOrderId = 12,
            SellerOrder = so2,
            CustomerId = 50,
            Status = ReturnStatuses.ItemsReceived,
            Items =
            [
                new ReturnRequestItem
                {
                    ReturnItemId = 200,
                    OrderItemId = 2000,
                    Quantity = 1,
                    InspectionResult = InspectionResults.Pending,
                    RestockLocationId = 10,
                    OrderItem = new OrderItem { OrderItemId = 2000, VariantId = 5, UnitPrice = 600_000m, Quantity = 1 }
                }
            ]
        };
        returnRepo.ReturnRequests.Add(rr);

        var service = new ReturnService(
            returnRepo,
            refundRepo,
            new NoopLedger(),
            new StubApprovedSellerResolver(1),
            new StubUnitOfWork(),
            new StubActor(9, null, RoleNames.WarehouseStaff),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator());

        await service.InspectItemAsync(20, 200, new InspectReturnItemRequestDto
        {
            InspectionResult = InspectionResults.Good,
            RestockLocationId = 11
        });

        Assert.Equal(2, refundRepo.Refunds.Count);
        var secondRefund = refundRepo.Refunds[1];
        Assert.Equal(600_000m, secondRefund.Amount);
        Assert.Equal(RefundStatuses.Pending, secondRefund.RefundStatus);
    }

    // ==================== BUG-H06 ====================

    [Fact]
    public async Task RefundService_CompleteAsync_WithOtherPendingRefund_MarksPartiallyRefundedNotRefunded()
    {
        var refundRepo = new InMemoryRefundRepo();
        var payment = new Payment
        {
            PaymentId = 200,
            OrderId = 2,
            PaymentMethod = PaymentMethods.BankTransfer,
            Amount = 1_000_000m,
            PaymentStatus = PaymentStatuses.Paid
        };
        refundRepo.Payments.Add(payment);

        var refund1 = new Refund { RefundId = 1, PaymentId = 200, Amount = 400_000m, RefundStatus = RefundStatuses.Approved, Payment = payment };
        var refund2 = new Refund { RefundId = 2, PaymentId = 200, Amount = 600_000m, RefundStatus = RefundStatuses.Pending, Payment = payment };
        refundRepo.Refunds.AddRange([refund1, refund2]);

        var service = new RefundService(
            refundRepo,
            new StubUnitOfWork(),
            new StubActor(1, null, RoleNames.Admin),
            new RefundQueryValidator(),
            new RejectRefundRequestValidator());

        await service.CompleteAsync(1);

        Assert.Equal(RefundStatuses.Completed, refund1.RefundStatus);
        Assert.Equal(PaymentStatuses.PartiallyRefunded, payment.PaymentStatus);
    }

    [Fact]
    public async Task RefundService_CompleteAsync_PartialReturn_KeepsSellerOrderDelivered()
    {
        var refundRepo = new InMemoryRefundRepo();
        var payment = new Payment
        {
            PaymentId = 300,
            OrderId = 3,
            PaymentMethod = PaymentMethods.BankTransfer,
            Amount = 300_000m,
            PaymentStatus = PaymentStatuses.Paid
        };
        refundRepo.Payments.Add(payment);

        var order = new Order { OrderId = 3, OrderCode = "ORD-PARTIAL", OrderStatus = OrderStatuses.Completed, Payments = [payment] };
        var so = new SellerOrder
        {
            SellerOrderId = 30,
            OrderId = 3,
            SellerId = 1,
            Status = SellerOrderStatuses.Delivered,
            Order = order,
            Items = [new OrderItem { OrderItemId = 3000, VariantId = 1, UnitPrice = 100_000m, Quantity = 3 }]
        };
        order.SellerOrders.Add(so);

        var rr = new ReturnRequest
        {
            ReturnRequestId = 300,
            SellerOrderId = 30,
            SellerOrder = so,
            Status = ReturnStatuses.Inspected,
            Items = [new ReturnRequestItem { ReturnItemId = 1, OrderItemId = 3000, Quantity = 1 }]
        };
        so.ReturnRequests.Add(rr);

        var refund = new Refund
        {
            RefundId = 3,
            PaymentId = 300,
            SellerOrderId = 30,
            ReturnRequestId = 300,
            ReturnRequest = rr,
            Amount = 100_000m,
            RefundStatus = RefundStatuses.Approved,
            Payment = payment
        };
        refundRepo.Refunds.Add(refund);

        var service = new RefundService(
            refundRepo,
            new StubUnitOfWork(),
            new StubActor(1, null, RoleNames.Admin),
            new RefundQueryValidator(),
            new RejectRefundRequestValidator());

        await service.CompleteAsync(3);

        Assert.Equal(ReturnStatuses.Completed, rr.Status);
        Assert.Equal(SellerOrderStatuses.Delivered, so.Status);
    }

    // ==================== BUG-H10 ====================

    [Fact]
    public async Task ReturnService_DualRoleCustomerAndSeller_CanViewOwnCustomerReturnById()
    {
        var returnRepo = new InMemoryReturnRepo();
        var refundRepo = new InMemoryRefundRepo();

        var rr = new ReturnRequest
        {
            ReturnRequestId = 55,
            RequestCode = "RT-55",
            SellerOrderId = 550,
            CustomerId = 77,
            Status = ReturnStatuses.Requested,
            SellerOrder = new SellerOrder { SellerOrderId = 550, SellerId = 880 }
        };
        returnRepo.ReturnRequests.Add(rr);

        var service = new ReturnService(
            returnRepo,
            refundRepo,
            new NoopLedger(),
            new StubApprovedSellerResolver(770),
            new StubUnitOfWork(),
            new StubActor(77, sellerId: 770, RoleNames.Customer, RoleNames.Seller),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator());

        var dto = await service.GetReturnByIdAsync(55);

        Assert.Equal(55, dto.ReturnRequestId);
        Assert.Equal(77, dto.CustomerId);

        // Thêm 1 đơn trả hàng do shop của User 77 bán (SellerId = 770) để test GetReturnsAsync với scope
        returnRepo.ReturnRequests.Add(new ReturnRequest
        {
            ReturnRequestId = 56,
            RequestCode = "RT-56",
            SellerOrderId = 560,
            CustomerId = 999,
            Status = ReturnStatuses.Requested,
            SellerOrder = new SellerOrder { SellerOrderId = 560, SellerId = 770 }
        });

        var allDual = await service.GetReturnsAsync(new ReturnQueryDto());
        Assert.Equal(2, allDual.Items.Count);

        var onlyCustomer = await service.GetReturnsAsync(new ReturnQueryDto { Scope = "customer" });
        Assert.Single(onlyCustomer.Items, x => x.ReturnRequestId == 55);

        var onlySeller = await service.GetReturnsAsync(new ReturnQueryDto { Scope = "seller" });
        Assert.Single(onlySeller.Items, x => x.ReturnRequestId == 56);
    }
}
