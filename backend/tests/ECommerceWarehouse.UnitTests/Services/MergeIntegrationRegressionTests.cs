using System.Reflection;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Controllers.Order;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using DomainSeller = ECommerceWarehouse.Domain.Entities.Seller.Seller;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Kiểm thử hồi quy tích hợp sau merge giữa feature/cart-management-ofhoa và feature/namnh-full:
/// 1. Kiến trúc SePay + COD & bảo mật callback thanh toán
/// 2. Công thức OrderRefundCalculator (voucher shop + sàn, hoàn trả một phần, fallback)
/// 3. Quy trình trả hàng (khách hủy yêu cầu, kiểm định & hoàn tiền + thông báo realtime)
/// 4. Tồn kho & phiếu xuất đặc biệt thủ công (Adjustment/Disposal/ReturnToSeller)
/// </summary>
public class MergeIntegrationRegressionTests
{
    #region 1. OrderRefundCalculator Tests

    [Fact]
    public void OrderRefundCalculator_MultiSellerWithShopAndPlatformVouchers_ProratesAccurately()
    {
        var so1 = new SellerOrder { SellerOrderId = 1, Subtotal = 200_000m, ShopDiscountAmount = 20_000m }; // net before platform = 180k
        var so2 = new SellerOrder { SellerOrderId = 2, Subtotal = 100_000m, ShopDiscountAmount = 0m };      // net before platform = 100k
        var order = new Order
        {
            OrderId = 10,
            Subtotal = 300_000m,
            DiscountAmount = 48_000m, // 20k shop + 28k platform
            ShippingFee = 30_000m,
            TotalAmount = 282_000m,
            SellerOrders = [so1, so2]
        };

        var net1 = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, so1);
        var net2 = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, so2);

        // platform = 28,000; orderAfterShop = 280,000 => 10% platform ratio
        Assert.Equal(162_000m, net1);
        Assert.Equal(90_000m, net2);
        Assert.Equal(order.Subtotal - order.DiscountAmount, net1 + net2);
    }

    [Fact]
    public void OrderRefundCalculator_PartialReturnItems_AppliesShopAndPlatformVoucherRatio()
    {
        var so1 = new SellerOrder { SellerOrderId = 1, Subtotal = 200_000m, ShopDiscountAmount = 20_000m };
        var so2 = new SellerOrder { SellerOrderId = 2, Subtotal = 100_000m, ShopDiscountAmount = 0m };
        var order = new Order
        {
            OrderId = 11,
            Subtotal = 300_000m,
            DiscountAmount = 48_000m,
            SellerOrders = [so1, so2]
        };

        // Return 100,000 raw items out of 200,000 SO1 subtotal (50%) => 50% of 162,000 = 81,000
        var refund = OrderRefundCalculator.ComputeReturnItemsNetRefund(order, so1, 100_000m);

        Assert.Equal(81_000m, refund);
    }

    [Fact]
    public void OrderRefundCalculator_WhenSellerOrdersCollectionNotLoaded_StillDeductsPlatformDiscount()
    {
        var so1 = new SellerOrder { SellerOrderId = 1, Subtotal = 200_000m, ShopDiscountAmount = 20_000m };
        var order = new Order
        {
            OrderId = 12,
            Subtotal = 200_000m,
            DiscountAmount = 40_000m, // 20k shop + 20k platform
            SellerOrders = []         // Simulate unloaded navigation collection
        };

        var net = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, so1);

        Assert.Equal(160_000m, net);
    }

    [Fact]
    public void OrderRefundCalculator_ExcessiveDiscount_ClampsToZero()
    {
        var so1 = new SellerOrder { SellerOrderId = 1, Subtotal = 50_000m, ShopDiscountAmount = 10_000m };
        var order = new Order
        {
            OrderId = 13,
            Subtotal = 50_000m,
            DiscountAmount = 100_000m,
            SellerOrders = [so1]
        };

        Assert.Equal(0m, OrderRefundCalculator.ComputeSellerOrderNetPaid(order, so1));
        Assert.Equal(0m, OrderRefundCalculator.ComputeReturnItemsNetRefund(order, so1, 50_000m));
    }

    #endregion

    #region 2. Payment Callback Security & SePay + COD Architecture Tests

    [Fact]
    public void PaymentsController_ProcessPaymentCallback_RequiresAdminPolicy()
    {
        var method = typeof(PaymentsController).GetMethod(nameof(PaymentsController.ProcessPaymentCallback));
        Assert.NotNull(method);

        var authorizeAttr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorizeAttr);
        Assert.Equal(RoleNames.Admin, authorizeAttr!.Policy);
    }

    [Fact]
    public async Task PaymentsController_InProductionWithSandboxDisabled_BlocksSandboxCallbackAndOnlineBypass()
    {
        var env = new StubWebHostEnvironment("Production");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:AllowSandboxCallback"] = "false" })
            .Build();

        var controller = new PaymentsController(new ThrowingOrderService(), env, config);

        // 1. Sandbox callback must return 403 and must NOT mention VNPay
        var cbResult = await controller.ProcessPaymentCallback(
            "sepay",
            new PaymentCallbackRequestDto { OrderId = 1, TransactionCode = "TX-1", Success = true },
            CancellationToken.None);

        var cbObj = Assert.IsType<ObjectResult>(cbResult.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, cbObj.StatusCode);
        var cbProblem = Assert.IsType<ProblemDetails>(cbObj.Value);
        Assert.Contains("SePay", cbProblem.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("VNPay", cbProblem.Detail, StringComparison.OrdinalIgnoreCase);

        // 2. Non-COD CreatePayment in Production must return 403 and direct to SePay VietQR
        var createResult = await controller.CreatePayment(
            1,
            new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.BankTransfer },
            CancellationToken.None);

        var createObj = Assert.IsType<ObjectResult>(createResult.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, createObj.StatusCode);
        var createProblem = Assert.IsType<ProblemDetails>(createObj.Value);
        Assert.Contains("SePay", createProblem.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("VNPay", createProblem.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SePayHelper_VerifyApiKey_EnforcesExactApiKeyMatch()
    {
        Assert.True(SePayHelper.VerifyApiKey("Apikey secret-key-12345", "secret-key-12345"));
        Assert.True(SePayHelper.VerifyApiKey("apikey secret-key-12345", "secret-key-12345"));
        Assert.False(SePayHelper.VerifyApiKey("Apikey wrong-key", "secret-key-12345"));
        Assert.False(SePayHelper.VerifyApiKey("Bearer secret-key-12345", "secret-key-12345"));
        Assert.False(SePayHelper.VerifyApiKey("Apikey secret-key-12345", ""));
        Assert.False(SePayHelper.VerifyApiKey(null, "secret-key-12345"));
    }

    #endregion

    #region 3. Return Flow (Customer Cancel + Inspection Prorated Refund + Notifications)

    [Fact]
    public async Task ReturnService_CancelAsync_CancelsRequestedReturnAndNotifiesSeller()
    {
        var seller = new DomainSeller { SellerId = 5, UserId = 500, BusinessName = "Shop A" };
        var so = new SellerOrder { SellerOrderId = 50, OrderId = 100, SellerId = 5, Seller = seller };
        var rr = new ReturnRequest
        {
            ReturnRequestId = 77,
            RequestCode = "RET-2026-0077",
            CustomerId = 10,
            SellerOrderId = 50,
            SellerOrder = so,
            Status = ReturnStatuses.Requested
        };

        var returnRepo = new StubReturnRepository(rr);
        var notif = new RecordingNotificationService();
        var service = BuildReturnService(returnRepo, new StubRefundRepository(), new RecordingLedger(), notif, currentUserId: 10, RoleNames.Customer);

        var dto = await service.CancelAsync(77);

        Assert.Equal(ReturnStatuses.Cancelled, rr.Status);
        Assert.Equal(ReturnStatuses.Cancelled, dto.Status);
        Assert.Contains(notif.UserNotifications, n => n.UserId == 500 && n.Type == NotificationTypes.ReturnUpdated);
    }

    [Fact]
    public async Task ReturnService_CancelAsync_WhenAlreadyApproved_ThrowsConflict()
    {
        var rr = new ReturnRequest
        {
            ReturnRequestId = 78,
            RequestCode = "RET-2026-0078",
            CustomerId = 10,
            SellerOrderId = 50,
            Status = ReturnStatuses.Approved
        };

        var service = BuildReturnService(new StubReturnRepository(rr), new StubRefundRepository(), new RecordingLedger(), null, currentUserId: 10, RoleNames.Customer);

        var ex = await Assert.ThrowsAsync<BusinessException>(() => service.CancelAsync(78));
        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidStatusTransition, ex.Code);
    }

    [Fact]
    public async Task ReturnService_InspectItemAsync_ComputesProratedRefundAndSendsAdminAndCustomerNotifications()
    {
        var so1 = new SellerOrder { SellerOrderId = 50, OrderId = 100, WarehouseId = 1, Subtotal = 200_000m, ShopDiscountAmount = 20_000m };
        var so2 = new SellerOrder { SellerOrderId = 51, OrderId = 100, WarehouseId = 1, Subtotal = 100_000m, ShopDiscountAmount = 0m };
        var payment = new Payment { PaymentId = 900, OrderId = 100, PaymentMethod = PaymentMethods.BankTransfer, Amount = 282_000m, PaymentStatus = PaymentStatuses.Paid };
        var order = new Order
        {
            OrderId = 100,
            OrderCode = "ORD-100",
            Subtotal = 300_000m,
            DiscountAmount = 48_000m, // 20k shop + 28k platform
            ShippingFee = 30_000m,
            TotalAmount = 282_000m,
            SellerOrders = [so1, so2],
            Payments = [payment]
        };
        so1.Order = order;
        so2.Order = order;

        var rr = new ReturnRequest
        {
            ReturnRequestId = 80,
            RequestCode = "RET-2026-0080",
            CustomerId = 10,
            SellerOrderId = 50,
            SellerOrder = so1,
            Status = ReturnStatuses.ItemsReceived,
            Items =
            [
                new ReturnRequestItem
                {
                    ReturnItemId = 1,
                    OrderItemId = 1001,
                    Quantity = 1,
                    InspectionResult = InspectionResults.Pending,
                    RestockLocationId = 10, // Source Returns zone
                    OrderItem = new OrderItem { OrderItemId = 1001, VariantId = 201, UnitPrice = 100_000m, Quantity = 2 }
                }
            ]
        };

        var returnRepo = new StubReturnRepository(rr)
        {
            Locations =
            {
                [20] = new WarehouseLocation { LocationId = 20, WarehouseId = 1, LocationCode = "A-01", StorageType = StorageTypes.Standard, IsActive = true, IsSellable = true }
            }
        };
        var refundRepo = new StubRefundRepository { LockedPayment = payment, ExistingNonRejectedTotal = 0m };
        var ledger = new RecordingLedger();
        var notif = new RecordingNotificationService();

        var service = BuildReturnService(returnRepo, refundRepo, ledger, notif, currentUserId: 99, RoleNames.WarehouseStaff);

        await service.InspectItemAsync(80, 1, new InspectReturnItemRequestDto
        {
            InspectionResult = InspectionResults.Good,
            RestockLocationId = 20
        });

        Assert.Equal(ReturnStatuses.Inspected, rr.Status);
        Assert.Single(ledger.TransferCalls);
        Assert.Single(refundRepo.AddedRefunds);
        // 100k / 200k of SO1 net (162k) = 81,000
        Assert.Equal(81_000m, refundRepo.AddedRefunds[0].Amount);
        Assert.Contains(notif.RoleNotifications, n => n.Roles.Contains(RoleNames.Admin) && n.Type == NotificationTypes.AdminRefundPending);
        Assert.Contains(notif.UserNotifications, n => n.UserId == 10 && n.Type == NotificationTypes.ReturnUpdated);
    }

    #endregion

    #region 4. Manual Special Inventory Issue & Stock Deduction Tests

    [Fact]
    public async Task IssueService_CreateManualIssueAsync_RejectsOrderFulfillmentAndInsufficientStock()
    {
        var issueRepo = new StubIssueRepository { AvailableStock = 3 };
        var service = new IssueService(
            issueRepo,
            new StubOrderRepoForIssue(),
            new RecordingLedger(),
            new NoopUnitOfWork(),
            new StubCurrentUser(5, RoleNames.WarehouseManager),
            new IssueQueryValidator(),
            new ScanIssueLineRequestValidator());

        var badTypeEx = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateManualIssueAsync(new CreateManualIssueRequestDto
            {
                WarehouseId = 1,
                IssueType = IssueTypes.OrderFulfillment,
                Note = "Invalid manual type",
                Details = [new CreateManualIssueDetailDto { LocationId = 10, VariantId = 100, Quantity = 1 }]
            }));
        Assert.Equal(400, badTypeEx.HttpStatus);

        var stockEx = await Assert.ThrowsAsync<BusinessException>(() =>
            service.CreateManualIssueAsync(new CreateManualIssueRequestDto
            {
                WarehouseId = 1,
                IssueType = IssueTypes.Disposal,
                Note = "Hủy hàng hư hỏng",
                Details = [new CreateManualIssueDetailDto { LocationId = 10, VariantId = 100, Quantity = 5 }]
            }));
        Assert.Equal(409, stockEx.HttpStatus);
        Assert.Equal(ErrorCodes.InsufficientStock, stockEx.Code);
    }

    [Fact]
    public async Task IssueService_ManualSpecialIssue_CreateAndDispatchDeductsStockUsingDetailWarehouseAndIssueType()
    {
        var issueRepo = new StubIssueRepository { AvailableStock = 10 };
        var ledger = new RecordingLedger();
        var service = new IssueService(
            issueRepo,
            new StubOrderRepoForIssue(),
            ledger,
            new NoopUnitOfWork(),
            new StubCurrentUser(5, RoleNames.WarehouseManager),
            new IssueQueryValidator(),
            new ScanIssueLineRequestValidator());

        var created = await service.CreateManualIssueAsync(new CreateManualIssueRequestDto
        {
            WarehouseId = 2,
            IssueType = IssueTypes.Disposal,
            Note = "Xuất hủy hàng hết hạn",
            Details = [new CreateManualIssueDetailDto { LocationId = 15, VariantId = 200, Quantity = 4 }]
        });

        Assert.Equal(IssueStatuses.Draft, created.Status);
        Assert.Equal(IssueTypes.Disposal, created.IssueType);

        // Move issue to Packed state without approval -> must reject Dispatch (maker-checker)
        var stored = issueRepo.StoredIssue!;
        stored.Status = IssueStatuses.Packed;
        stored.Details.First().PickedQuantity = 4;

        var unapprovedEx = await Assert.ThrowsAsync<BusinessException>(() => service.DispatchAsync(stored.IssueId));
        Assert.Equal(409, unapprovedEx.HttpStatus);

        // Approve by a different manager -> Dispatch succeeds and deducts stock
        stored.ApprovedBy = 99;
        await service.DispatchAsync(stored.IssueId);

        Assert.Equal(IssueStatuses.Dispatched, stored.Status);
        var adjust = Assert.Single(ledger.AdjustCalls);
        Assert.Equal(2, adjust.WarehouseId);
        Assert.Equal(15, adjust.LocationId);
        Assert.Equal(200, adjust.VariantId);
        Assert.Equal(-4, adjust.DeltaQuantity);
        Assert.Contains(IssueTypes.Disposal, adjust.Note);
    }

    #endregion

    #region Helpers & Stubs

    private static ReturnService BuildReturnService(
        IReturnRepository returnRepo,
        IRefundRepository refundRepo,
        IInventoryLedgerService ledger,
        INotificationService? notif,
        long currentUserId,
        params string[] roles)
        => new(
            returnRepo,
            refundRepo,
            ledger,
            new StubSellerResolver(),
            new NoopUnitOfWork(),
            new StubCurrentUser(currentUserId, roles),
            new ReturnQueryValidator(),
            new CreateReturnRequestValidator(),
            new RejectReturnRequestValidator(),
            new InspectReturnItemRequestValidator(),
            notif);

    private sealed class NoopUnitOfWork : IUnitOfWork
    {
        public IGenericRepository<T> Repository<T>() where T : class => throw new NotImplementedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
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

    private sealed class StubSellerResolver : IApprovedSellerResolver
    {
        public Task<DomainSeller> RequireApprovedSellerAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new DomainSeller { SellerId = 5, UserId = 500, BusinessName = "Shop A" });
    }

    private sealed class StubWebHostEnvironment(string envName) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "Test";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ThrowingOrderService : IOrderService
    {
        public Task<CheckoutPreviewResponseDto> PreviewCheckoutAsync(CheckoutPreviewRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto> CheckoutAsync(string idempotencyKey, CheckoutRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderListItemDto>> GetMyOrdersAsync(OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderStatusCountsDto> GetMyOrderStatusCountsAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto> GetMyOrderByIdAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderTrackingDto> GetMyOrderTrackingAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto> GetAdminOrderByIdAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto> CancelMyOrderAsync(long orderId, CancelOrderRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto> CancelMySellerOrderAsync(long orderId, long sellerOrderId, CancelOrderRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto> ConfirmReceivedAsync(long orderId, long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentDto> CreateCodPaymentAsync(long orderId, CreatePaymentRequestDto request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Should be blocked before calling service");
        public Task<PaymentDto> ProcessPaymentCallbackAsync(string provider, PaymentCallbackRequestDto request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Should be blocked before calling service");
        public Task<int> ExpireOverdueOrdersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> AutoCompleteDeliveredOrdersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<(long UserId, string Type, string Title)> UserNotifications { get; } = [];
        public List<(IReadOnlyCollection<string> Roles, string Type, string Title)> RoleNotifications { get; } = [];

        public Task CreateForUserAsync(long userId, string type, string title, string message, string? linkUrl = null, bool sendCustomerEmailIfImportant = false, CancellationToken cancellationToken = default)
        {
            UserNotifications.Add((userId, type, title));
            return Task.CompletedTask;
        }

        public Task CreateForRolesAsync(IReadOnlyCollection<string> roleNames, string type, string title, string message, string? linkUrl = null, CancellationToken cancellationToken = default)
        {
            RoleNotifications.Add((roleNames, type, title));
            return Task.CompletedTask;
        }

        public Task<PagedResult<NotificationDto>> GetMyNotificationsAsync(NotificationQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationUnreadCountDto> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationDto> MarkAsReadAsync(long notificationId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class RecordingLedger : IInventoryLedgerService
    {
        public List<(long WarehouseId, long LocationId, long VariantId, int DeltaQuantity, string Note)> AdjustCalls { get; } = [];
        public List<(long WarehouseId, long Src, long Dst, long VariantId, int Qty)> TransferCalls { get; } = [];

        public Task IncreaseOnHandAsync(long warehouseId, long locationId, long variantId, int quantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AdjustOnHandAsync(long warehouseId, long locationId, long variantId, int deltaQuantity, string movementType, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            AdjustCalls.Add((warehouseId, locationId, variantId, deltaQuantity, note ?? string.Empty));
            return Task.CompletedTask;
        }
        public Task ReserveStockAtomicAsync(long inventoryId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseReservationAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DispatchReservedStockAsync(long locationId, long variantId, int quantity, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TransferAdjustmentAsync(long warehouseId, long sourceLocationId, long destinationLocationId, long variantId, int quantity, string referenceType, long referenceId, long? createdBy, string? note = null, CancellationToken cancellationToken = default)
        {
            TransferCalls.Add((warehouseId, sourceLocationId, destinationLocationId, variantId, quantity));
            return Task.CompletedTask;
        }
        public Task PutawayAsync(PutawayRequestDto request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<PagedResult<InventoryItemDto>> GetInventoryAsync(InventoryQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VariantAvailabilityDto> GetVariantAvailabilityAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<StockMovementDto>> GetStockMovementsAsync(StockMovementQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubReturnRepository(ReturnRequest returnRequest) : IReturnRepository
    {
        public Dictionary<long, WarehouseLocation> Locations { get; } = [];
        public Task<SellerOrder?> GetSellerOrderForReturnAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<SellerOrder?> GetSellerOrderForReturnForUpdateAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<bool> IsSellerOrderSettledAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> GetAlreadyReturnedQuantityAsync(long orderItemId, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<PagedResult<ReturnRequestDto>> GetPagedAsync(ReturnQueryDto query, long? customerIdFilter = null, long? sellerIdFilter = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ReturnRequest?> GetByIdWithDetailsAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult(returnRequest.ReturnRequestId == returnRequestId ? returnRequest : null);
        public Task<ReturnRequest?> GetByIdWithDetailsForUpdateAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult(returnRequest.ReturnRequestId == returnRequestId ? returnRequest : null);
        public Task<ReturnRequestDto?> GetDtoByIdAsync(long returnRequestId, CancellationToken cancellationToken = default)
            => Task.FromResult<ReturnRequestDto?>(new ReturnRequestDto
            {
                ReturnRequestId = returnRequest.ReturnRequestId,
                RequestCode = returnRequest.RequestCode,
                Status = returnRequest.Status
            });
        public Task<WarehouseLocation?> GetReturnZoneLocationAsync(long warehouseId, long? preferredLocationId, CancellationToken cancellationToken = default) => Task.FromResult<WarehouseLocation?>(null);
        public Task<WarehouseLocation?> GetLocationByIdAsync(long locationId, CancellationToken cancellationToken = default)
            => Task.FromResult(Locations.TryGetValue(locationId, out var loc) ? loc : null);
        public Task AddAsync(ReturnRequest rr, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubRefundRepository : IRefundRepository
    {
        public Payment? LockedPayment { get; set; }
        public decimal ExistingNonRejectedTotal { get; set; }
        public List<Refund> AddedRefunds { get; } = [];

        public Task<PagedResult<RefundDto>> GetPagedAsync(RefundQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Refund?> GetByIdWithDetailsAsync(long refundId, CancellationToken cancellationToken = default) => Task.FromResult<Refund?>(null);
        public Task<Refund?> GetByIdWithDetailsForUpdateAsync(long refundId, CancellationToken cancellationToken = default) => Task.FromResult<Refund?>(null);
        public Task<RefundDto?> GetDtoByIdAsync(long refundId, CancellationToken cancellationToken = default) => Task.FromResult<RefundDto?>(null);
        public Task<Payment?> GetPaymentForUpdateAsync(long paymentId, CancellationToken cancellationToken = default) => Task.FromResult(LockedPayment);
        public Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(long paymentId, CancellationToken cancellationToken = default) => Task.FromResult(ExistingNonRejectedTotal);
        public Task<decimal> GetTotalCompletedRefundsForPaymentAsync(long paymentId, long? excludeRefundId = null, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task<bool> IsSellerOrderFullyReturnedAsync(long sellerOrderId, long completingReturnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExistsForReturnRequestAsync(long returnRequestId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(Refund refund, CancellationToken cancellationToken = default)
        {
            AddedRefunds.Add(refund);
            return Task.CompletedTask;
        }
    }

    private sealed class StubIssueRepository : IInventoryIssueRepository
    {
        public int AvailableStock { get; set; } = 10;
        public InventoryIssue? StoredIssue { get; private set; }
        private long _nextId = 100;

        public Task<PagedResult<IssueDto>> GetPagedAsync(IssueQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InventoryIssue?> GetByIdWithDetailsAsync(long issueId, CancellationToken cancellationToken = default)
            => Task.FromResult(StoredIssue?.IssueId == issueId ? StoredIssue : null);
        public Task<InventoryIssue?> GetByIdWithDetailsForUpdateAsync(long issueId, CancellationToken cancellationToken = default)
            => Task.FromResult(StoredIssue?.IssueId == issueId ? StoredIssue : null);
        public Task<IssueDto?> GetDtoByIdAsync(long issueId, CancellationToken cancellationToken = default)
            => Task.FromResult(StoredIssue == null ? null : new IssueDto
            {
                IssueId = StoredIssue.IssueId,
                IssueCode = StoredIssue.IssueCode,
                WarehouseId = StoredIssue.WarehouseId,
                IssueType = StoredIssue.IssueType,
                Status = StoredIssue.Status
            });
        public Task<bool> ExistsForSellerOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<List<InventoryIssue>> GetBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<InventoryIssue>>([]);
        public Task<bool> WarehouseExistsAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> LocationBelongsToWarehouseAsync(long locationId, long warehouseId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<int> GetAvailableQuantityAsync(long warehouseId, long locationId, long variantId, CancellationToken cancellationToken = default) => Task.FromResult(AvailableStock);
        public Task AddAsync(InventoryIssue issue, CancellationToken cancellationToken = default)
        {
            issue.IssueId = _nextId++;
            StoredIssue = issue;
            return Task.CompletedTask;
        }
    }

    private sealed class StubOrderRepoForIssue : IOrderRepository
    {
        public Task<Order?> GetByIdempotencyKeyAsync(long customerId, string idempotencyKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Domain.Entities.Customer.UserAddress?> GetCustomerAddressAsync(long customerId, long addressId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Domain.Entities.Customer.CartItem>> GetCartItemsForCheckoutAsync(long customerId, IReadOnlyCollection<long>? cartItemIds, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Inventory>> GetSellablePlatformInventoriesAsync(long variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddOrderAsync(Order order, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStockReservationAsync(StockReservation reservation, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddStatusHistoryAsync(OrderStatusHistory history, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddPaymentAsync(Payment payment, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveCartItems(IEnumerable<Domain.Entities.Customer.CartItem> items) { }
        public Task<PagedResult<OrderListItemDto>> GetCustomerOrdersPagedAsync(long customerId, OrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderStatusCountsDto> GetCustomerOrderStatusCountsAsync(long customerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetOrderDetailForCustomerAsync(long customerId, long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderListItemDto>> GetAdminOrdersPagedAsync(AdminOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDetailDto?> GetAdminOrderDetailAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Order?> GetOrderWithDetailsForUpdateAsync(long orderId, CancellationToken cancellationToken = default) => Task.FromResult<Order?>(null);
        public Task<List<StockReservation>> GetActiveReservationsByOrderItemsAsync(IReadOnlyCollection<long> orderItemIds, CancellationToken cancellationToken = default) => Task.FromResult<List<StockReservation>>([]);
        public Task<PagedResult<SellerOrderListItemDto>> GetSellerOrdersPagedAsync(long sellerId, SellerOrderQueryDto query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderStatusCountsDto> GetSellerOrderStatusCountsAsync(long sellerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrderDetailDto?> GetSellerOrderDetailAsync(long sellerId, long sellerOrderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<SellerOrder?> GetSellerOrderWithOrderAsync(long sellerOrderId, CancellationToken cancellationToken = default) => Task.FromResult<SellerOrder?>(null);
        public Task<List<Order>> GetExpiredPendingOrdersAsync(DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<List<Order>>([]);
        public Task<List<SellerOrder>> GetDeliveredSellerOrdersOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default) => Task.FromResult<List<SellerOrder>>([]);
        public Task<List<InventoryIssue>> GetUnDispatchedIssuesBySellerOrderIdsAsync(IReadOnlyCollection<long> sellerOrderIds, CancellationToken cancellationToken = default) => Task.FromResult<List<InventoryIssue>>([]);
    }

    #endregion
}
