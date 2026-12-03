using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-C02:
/// Chặn Seller xác nhận đơn thanh toán Online đang PendingPayment.
/// </summary>
public class SellerOrderConfirmIntegrationTests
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
    public async Task ConfirmSellerOrderAsync_OnRealMySql_UnpaidBankTransferOrder_RejectedAndCreatesNoIssue()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var customerId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var seller = await context.Sellers.AsNoTracking().FirstAsync();
            var warehouseId = await context.Warehouses.AsNoTracking()
                .Where(w => w.WarehouseType == WarehouseTypes.Platform)
                .Select(w => w.WarehouseId)
                .FirstAsync();
            var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

            var order = new Order
            {
                CustomerId = customerId,
                OrderCode = $"ORD-C02-{suffix}",
                RecipientName = "Test C02",
                RecipientPhone = "0912345678",
                ShippingProvince = "Hà Nội",
                ShippingDistrict = "Cầu Giấy",
                ShippingWard = "Mai Dịch",
                ShippingStreetAddress = "1 Test Street",
                Subtotal = 150_000m,
                ShippingFee = 0m,
                DiscountAmount = 0m,
                TotalAmount = 150_000m,
                OrderStatus = OrderStatuses.PendingPayment,
                ExpiresAt = DateTime.UtcNow.AddMinutes(30)
            };
            var sellerOrder = new SellerOrder
            {
                SellerId = seller.SellerId,
                WarehouseId = warehouseId,
                Subtotal = 150_000m,
                Status = SellerOrderStatuses.Pending
            };
            order.SellerOrders.Add(sellerOrder);
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            context.Payments.Add(new Payment
            {
                OrderId = order.OrderId,
                PaymentMethod = PaymentMethods.BankTransfer,
                Amount = 150_000m,
                PaymentStatus = PaymentStatuses.Pending
            });
            await context.SaveChangesAsync();

            var orderRepo = new OrderRepository(context);
            var refundRepo = new RefundRepository(context);
            var issueRepo = new InventoryIssueRepository(context);
            var invRepo = new InventoryRepository(context);
            var uow = new UnitOfWork(context);
            var sellerUser = new StubSellerUser(seller.UserId, seller.SellerId);
            var ledger = new InventoryLedgerService(invRepo, uow, sellerUser, new ECommerceWarehouse.Application.Validators.Warehouse.InventoryQueryValidator(), new ECommerceWarehouse.Application.Validators.Warehouse.StockMovementQueryValidator());

            var service = new SellerOrderService(
                orderRepo,
                refundRepo,
                issueRepo,
                ledger,
                new ApprovedSellerResolver(new SellerRepository(context), sellerUser),
                uow,
                sellerUser,
                new SellerOrderQueryValidator(),
                new CancelSellerOrderRequestValidator());

            var ex = await Assert.ThrowsAsync<BusinessException>(() => service.ConfirmSellerOrderAsync(sellerOrder.SellerOrderId));
            Assert.Equal(ErrorCodes.InvalidStatusTransition, ex.Code);

            var dbOrderStatus = await context.Orders.AsNoTracking()
                .Where(o => o.OrderId == order.OrderId)
                .Select(o => o.OrderStatus)
                .FirstAsync();
            Assert.Equal(OrderStatuses.PendingPayment, dbOrderStatus);

            var issueCount = await context.InventoryIssues.AsNoTracking()
                .CountAsync(i => i.SellerOrderId == sellerOrder.SellerOrderId);
            Assert.Equal(0, issueCount);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
