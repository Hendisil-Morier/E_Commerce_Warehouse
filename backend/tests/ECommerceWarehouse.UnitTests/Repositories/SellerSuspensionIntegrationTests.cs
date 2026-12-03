using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Review;
using ECommerceWarehouse.Application.DTOs.Seller;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Review;
using ECommerceWarehouse.Application.Validators.Seller;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-H09:
/// Sau khi Admin đình chỉ Seller (Status = Suspended), Seller bị chặn tức thì (403 SELLER_NOT_APPROVED)
/// khi xác nhận đơn hàng, hủy đơn hàng hoặc cập nhật hồ sơ.
/// </summary>
public class SellerSuspensionIntegrationTests
{
    private sealed class StubSellerUser(long userId, long sellerId) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => [RoleNames.Seller];
        public long? SellerId => sellerId;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(sellerId);
    }

    private static ApplicationDbContext CreateRealMySqlContext()
    {
        var connStr = ResolveConnectionString();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseMySql(connStr, new MySqlServerVersion(new Version(8, 0, 16)))
            .Options;
        return new ApplicationDbContext(options);
    }

    private static string ResolveConnectionString()
    {
        var envConn = Environment.GetEnvironmentVariable("ECOMMERCE_TEST_CONNECTION");
        if (!string.IsNullOrWhiteSpace(envConn)) return envConn;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var webApiDir = Path.Combine(dir.FullName, "src", "ECommerceWarehouse.WebAPI");
            if (Directory.Exists(webApiDir))
            {
                foreach (var file in new[] { "appsettings.Development.json", "appsettings.json" })
                {
                    var full = Path.Combine(webApiDir, file);
                    if (!File.Exists(full)) continue;
                    using var doc = JsonDocument.Parse(File.ReadAllText(full));
                    if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs) &&
                        cs.TryGetProperty("DefaultConnection", out var dc) &&
                        !string.IsNullOrWhiteSpace(dc.GetString()))
                    {
                        return dc.GetString()!;
                    }
                }
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Không tìm thấy ConnectionStrings:DefaultConnection.");
    }

    [Fact]
    public async Task SuspendedSeller_BlockedFromConfirmingOrderAndUpdatingProfile_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var seller = await context.Sellers.FirstAsync(s => s.Status == SellerStatus.Approved);
            var customer = await context.Users.AsNoTracking().FirstAsync(u => u.UserId != seller.UserId);
            var warehouseId = await context.Warehouses.AsNoTracking().Select(w => w.WarehouseId).FirstAsync();

            var order = new Order
            {
                CustomerId = customer.UserId,
                OrderCode = $"ORD-H09-{Guid.NewGuid():N}"[..20],
                RecipientName = "Test H09",
                RecipientPhone = "0900000000",
                ShippingProvince = "HCM",
                ShippingDistrict = "Q1",
                ShippingWard = "P1",
                ShippingStreetAddress = "123 Test",
                Subtotal = 100_000m,
                TotalAmount = 100_000m,
                OrderStatus = OrderStatuses.Confirmed,
                CreatedAt = DateTime.UtcNow
            };
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            var sellerOrder = new SellerOrder
            {
                OrderId = order.OrderId,
                SellerId = seller.SellerId,
                WarehouseId = warehouseId,
                Subtotal = 100_000m,
                Status = SellerOrderStatuses.Pending,
                CreatedAt = DateTime.UtcNow
            };
            context.SellerOrders.Add(sellerOrder);
            context.Payments.Add(new Payment
            {
                OrderId = order.OrderId,
                PaymentMethod = PaymentMethods.COD,
                Amount = 100_000m,
                PaymentStatus = PaymentStatuses.Pending
            });
            await context.SaveChangesAsync();

            // Admin đình chỉ Seller
            seller.Status = SellerStatus.Suspended;
            await context.SaveChangesAsync();

            var currentUser = new StubSellerUser(seller.UserId, seller.SellerId);
            var sellerRepo = new SellerRepository(context);
            var uow = new UnitOfWork(context);

            var sellerService = new SellerService(
                sellerRepo,
                uow,
                currentUser,
                new RegisterSellerRequestValidator(),
                new RejectSellerRequestValidator(),
                new SuspendSellerRequestValidator(),
                new SellerListQueryValidator());

            var profileEx = await Assert.ThrowsAsync<BusinessException>(() =>
                sellerService.UpdateMySellerAsync(new UpdateSellerProfileRequestDto
                {
                    BusinessName = "Đổi tên khi bị đình chỉ",
                    Description = "Test"
                }));
            Assert.Equal(ErrorCodes.SellerNotApproved, profileEx.Code);
            Assert.Equal(409, profileEx.HttpStatus);

            var ledger = new InventoryLedgerService(
                new InventoryRepository(context),
                uow,
                currentUser,
                new InventoryQueryValidator(),
                new StockMovementQueryValidator());

            var sellerOrderService = new SellerOrderService(
                new OrderRepository(context),
                new RefundRepository(context),
                new InventoryIssueRepository(context),
                ledger,
                new ApprovedSellerResolver(sellerRepo, currentUser),
                uow,
                currentUser,
                new SellerOrderQueryValidator(),
                new CancelSellerOrderRequestValidator());

            var confirmEx = await Assert.ThrowsAsync<BusinessException>(() =>
                sellerOrderService.ConfirmSellerOrderAsync(sellerOrder.SellerOrderId));
            Assert.Equal(ErrorCodes.SellerNotApproved, confirmEx.Code);
            Assert.Equal(409, confirmEx.HttpStatus);

            var cancelEx = await Assert.ThrowsAsync<BusinessException>(() =>
                sellerOrderService.CancelSellerOrderAsync(sellerOrder.SellerOrderId, new CancelSellerOrderRequestDto { Reason = "Thử hủy khi bị đình chỉ" }));
            Assert.Equal(ErrorCodes.SellerNotApproved, cancelEx.Code);
            Assert.Equal(409, cancelEx.HttpStatus);

            // Chuyển đơn con sang Delivered để thỏa trigger tạo ReturnRequest trên MySQL thật
            sellerOrder.Status = SellerOrderStatuses.Delivered;
            await context.SaveChangesAsync();

            var rr = new ReturnRequest
            {
                SellerOrderId = sellerOrder.SellerOrderId,
                CustomerId = customer.UserId,
                RequestCode = $"RT-H09-{Guid.NewGuid():N}"[..20],
                Reason = "Test suspended seller return",
                Status = ReturnStatuses.Requested,
                CreatedAt = DateTime.UtcNow
            };
            context.ReturnRequests.Add(rr);
            await context.SaveChangesAsync();

            var returnService = new ReturnService(
                new ReturnRepository(context),
                new RefundRepository(context),
                ledger,
                new ApprovedSellerResolver(sellerRepo, currentUser),
                uow,
                currentUser,
                new ReturnQueryValidator(),
                new CreateReturnRequestValidator(),
                new RejectReturnRequestValidator(),
                new InspectReturnItemRequestValidator());

            var approveReturnEx = await Assert.ThrowsAsync<BusinessException>(() =>
                returnService.ApproveAsync(rr.ReturnRequestId));
            Assert.Equal(ErrorCodes.SellerNotApproved, approveReturnEx.Code);
            Assert.Equal(409, approveReturnEx.HttpStatus);

            var rejectReturnEx = await Assert.ThrowsAsync<BusinessException>(() =>
                returnService.RejectAsync(rr.ReturnRequestId, new RejectReturnRequestDto { Reason = "Từ chối khi bị đình chỉ" }));
            Assert.Equal(ErrorCodes.SellerNotApproved, rejectReturnEx.Code);
            Assert.Equal(409, rejectReturnEx.HttpStatus);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
