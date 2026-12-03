using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho Nhóm H2 (BUG-H03, BUG-H07):
/// - OrderRepository.GetOrderWithDetailsForUpdateAsync chạy SELECT ... FOR UPDATE hợp lệ trên MySQL 8.0.
/// - Thanh toán đơn quá hạn trả 409 ORDER_EXPIRED.
/// - Callback sandbox thanh toán trực tuyến chuyển PendingPayment -> Confirmed + Paid và idempotent khi replay.
/// </summary>
public class OrderPaymentIntegrationTests
{
    private sealed class StubActor(long userId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => null;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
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
    public async Task OrderForUpdate_ExpiredOrderRejection_AndSandboxCallback_WorkOnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var customerId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var sellerId = await context.Sellers.AsNoTracking().Select(s => s.SellerId).FirstAsync();
            var warehouseId = await context.Warehouses.AsNoTracking().Select(w => w.WarehouseId).FirstAsync();
            var now = DateTime.UtcNow;

            var expiredOrder = new Order
            {
                CustomerId = customerId,
                OrderCode = $"ORD-H07E-{Guid.NewGuid():N}"[..24],
                IdempotencyKey = $"idem-h07e-{Guid.NewGuid():N}",
                RecipientName = "Test H07",
                RecipientPhone = "0900000071",
                ShippingProvince = "HN",
                ShippingDistrict = "CG",
                ShippingWard = "DV",
                ShippingStreetAddress = "1 H07",
                Subtotal = 100_000m,
                TotalAmount = 100_000m,
                OrderStatus = OrderStatuses.PendingPayment,
                ExpiresAt = now.AddMinutes(-5),
                CreatedAt = now.AddMinutes(-20)
            };
            expiredOrder.SellerOrders.Add(new SellerOrder { SellerId = sellerId, WarehouseId = warehouseId, Subtotal = 100_000m, Status = SellerOrderStatuses.Pending, CreatedAt = now });
            expiredOrder.Payments.Add(new Payment { PaymentMethod = PaymentMethods.BankTransfer, Amount = 100_000m, PaymentStatus = PaymentStatuses.Pending, CreatedAt = now });

            var activeOnlineOrder = new Order
            {
                CustomerId = customerId,
                OrderCode = $"ORD-H07A-{Guid.NewGuid():N}"[..24],
                IdempotencyKey = $"idem-h07a-{Guid.NewGuid():N}",
                RecipientName = "Test H07 Active",
                RecipientPhone = "0900000072",
                ShippingProvince = "HN",
                ShippingDistrict = "CG",
                ShippingWard = "DV",
                ShippingStreetAddress = "2 H07",
                Subtotal = 200_000m,
                TotalAmount = 200_000m,
                OrderStatus = OrderStatuses.PendingPayment,
                ExpiresAt = now.AddMinutes(15),
                CreatedAt = now
            };
            activeOnlineOrder.SellerOrders.Add(new SellerOrder { SellerId = sellerId, WarehouseId = warehouseId, Subtotal = 200_000m, Status = SellerOrderStatuses.Pending, CreatedAt = now });
            activeOnlineOrder.Payments.Add(new Payment { PaymentMethod = PaymentMethods.BankTransfer, Amount = 200_000m, PaymentStatus = PaymentStatuses.Pending, CreatedAt = now });

            context.Orders.AddRange(expiredOrder, activeOnlineOrder);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var orderRepo = new OrderRepository(context);
            var uow = new UnitOfWork(context);
            var actor = new StubActor(customerId, RoleNames.Customer);
            var ledger = new InventoryLedgerService(new InventoryRepository(context), uow, actor, new InventoryQueryValidator(), new StockMovementQueryValidator());
            var orderService = new OrderService(
                orderRepo,
                new RefundRepository(context),
                new InventoryIssueRepository(context),
                ledger,
                uow,
                actor,
                new CheckoutRequestValidator(),
                new CancelOrderRequestValidator(),
                new OrderQueryValidator(),
                new CreatePaymentRequestValidator());

            // 1. Đơn quá hạn bị từ chối 409 ORDER_EXPIRED
            var expEx = await Assert.ThrowsAsync<BusinessException>(() =>
                orderService.CreateCodPaymentAsync(expiredOrder.OrderId, new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.COD }));
            Assert.Equal(ErrorCodes.OrderExpired, expEx.Code);
            Assert.Equal(409, expEx.HttpStatus);

            // 2. Callback sandbox thanh toán thành công trên MySQL thật + idempotent replay
            var cb1 = await orderService.ProcessPaymentCallbackAsync("sandbox-momo", new PaymentCallbackRequestDto
            {
                OrderId = activeOnlineOrder.OrderId,
                TransactionCode = "MOMO-H07-001",
                Success = true
            });
            Assert.Equal(PaymentStatuses.Paid, cb1.PaymentStatus);
            Assert.NotNull(cb1.PaidAt);

            var dbOrderStatus = await context.Orders.AsNoTracking()
                .Where(o => o.OrderId == activeOnlineOrder.OrderId)
                .Select(o => new { o.OrderStatus, o.ExpiresAt })
                .SingleAsync();
            Assert.Equal(OrderStatuses.Confirmed, dbOrderStatus.OrderStatus);
            Assert.Null(dbOrderStatus.ExpiresAt);

            var cb2 = await orderService.ProcessPaymentCallbackAsync("sandbox-momo", new PaymentCallbackRequestDto
            {
                OrderId = activeOnlineOrder.OrderId,
                TransactionCode = "MOMO-H07-001",
                Success = true
            });
            Assert.Equal(cb1.PaymentId, cb2.PaymentId);
            Assert.Equal(PaymentStatuses.Paid, cb2.PaymentStatus);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
