using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Shipping;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-C03:
/// 1) Hủy đơn COD chưa giao không bao giờ sinh bản ghi Refund.
/// 2) Đơn COD chỉ chuyển PaymentStatus sang Paid khi vận đơn giao thành công (Delivered).
/// </summary>
public class CodLifecycleIntegrationTests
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
    public async Task CodOrder_CancelCreatesZeroRefunds_AndDeliveredMarksPaid_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var customerId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var sellerId = await context.Sellers.AsNoTracking().Select(s => s.SellerId).FirstAsync();
            var warehouseId = await context.Warehouses.AsNoTracking()
                .Where(w => w.WarehouseType == WarehouseTypes.Platform)
                .Select(w => w.WarehouseId)
                .FirstAsync();
            var carrierId = await context.Carriers.AsNoTracking().Select(c => c.CarrierId).FirstAsync();
            var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

            // Kịch bản A: Tạo đơn COD bằng CreateCodPaymentAsync -> hủy -> 0 Refund
            var orderCancel = new Order
            {
                CustomerId = customerId,
                OrderCode = $"ORD-C03A-{suffix}",
                RecipientName = "Test C03A",
                RecipientPhone = "0912345678",
                ShippingProvince = "Hà Nội",
                ShippingDistrict = "Cầu Giấy",
                ShippingWard = "Mai Dịch",
                ShippingStreetAddress = "1 Test",
                Subtotal = 120_000m,
                TotalAmount = 120_000m,
                OrderStatus = OrderStatuses.PendingPayment
            };
            orderCancel.SellerOrders.Add(new SellerOrder
            {
                SellerId = sellerId,
                WarehouseId = warehouseId,
                Subtotal = 120_000m,
                Status = SellerOrderStatuses.Pending
            });
            context.Orders.Add(orderCancel);
            await context.SaveChangesAsync();

            var orderRepo = new OrderRepository(context);
            var refundRepo = new RefundRepository(context);
            var issueRepo = new InventoryIssueRepository(context);
            var invRepo = new InventoryRepository(context);
            var uow = new UnitOfWork(context);
            var customerActor = new StubActor(customerId, RoleNames.Customer);
            var ledger = new InventoryLedgerService(invRepo, uow, customerActor, new InventoryQueryValidator(), new StockMovementQueryValidator());
            var orderService = new OrderService(
                orderRepo,
                refundRepo,
                issueRepo,
                ledger,
                uow,
                customerActor,
                new CheckoutRequestValidator(),
                new CancelOrderRequestValidator(),
                new OrderQueryValidator(),
                new CreatePaymentRequestValidator());

            var codPaymentDto = await orderService.CreateCodPaymentAsync(
                orderCancel.OrderId,
                new CreatePaymentRequestDto { PaymentMethod = PaymentMethods.COD });

            Assert.Equal(PaymentStatuses.Pending, codPaymentDto.PaymentStatus);
            Assert.Null(codPaymentDto.PaidAt);

            await orderService.CancelMyOrderAsync(orderCancel.OrderId, new CancelOrderRequestDto { Reason = "Hủy COD C03" });
            var refundCount = await context.Refunds.AsNoTracking().CountAsync(r => r.PaymentId == codPaymentDto.PaymentId);
            Assert.Equal(0, refundCount);

            // Kịch bản B: Đơn COD giao hàng thành công (Shipment -> Delivered) -> Payment chuyển sang Paid
            var orderDeliver = new Order
            {
                CustomerId = customerId,
                OrderCode = $"ORD-C03B-{suffix}",
                RecipientName = "Test C03B",
                RecipientPhone = "0912345678",
                ShippingProvince = "Hà Nội",
                ShippingDistrict = "Cầu Giấy",
                ShippingWard = "Mai Dịch",
                ShippingStreetAddress = "2 Test",
                Subtotal = 180_000m,
                TotalAmount = 180_000m,
                OrderStatus = OrderStatuses.Shipped
            };
            var soDeliver = new SellerOrder
            {
                SellerId = sellerId,
                WarehouseId = warehouseId,
                Subtotal = 180_000m,
                Status = SellerOrderStatuses.Shipped
            };
            orderDeliver.SellerOrders.Add(soDeliver);
            context.Orders.Add(orderDeliver);
            await context.SaveChangesAsync();

            var deliverPayment = new Payment
            {
                OrderId = orderDeliver.OrderId,
                PaymentMethod = PaymentMethods.COD,
                Amount = 180_000m,
                PaymentStatus = PaymentStatuses.Pending
            };
            context.Payments.Add(deliverPayment);

            var shipment = new Shipment
            {
                SellerOrderId = soDeliver.SellerOrderId,
                CarrierId = carrierId,
                TrackingNumber = $"TRK-C03-{suffix}",
                ShippingStatus = ShippingStatuses.InTransit,
                CodAmount = 180_000m
            };
            context.Shipments.Add(shipment);
            await context.SaveChangesAsync();

            var shipService = new ShipmentService(
                new ShipmentRepository(context),
                orderRepo,
                uow,
                new StubActor(customerId, RoleNames.WarehouseManager),
                new ShipmentQueryValidator(),
                new CreateShipmentRequestValidator(),
                new UpdateShipmentStatusRequestValidator());

            await shipService.UpdateShipmentStatusAsync(shipment.ShipmentId, new UpdateShipmentStatusRequestDto { Status = ShippingStatuses.Delivered });

            var dbPayment = await context.Payments.AsNoTracking().FirstAsync(p => p.PaymentId == deliverPayment.PaymentId);
            Assert.Equal(PaymentStatuses.Paid, dbPayment.PaymentStatus);
            Assert.NotNull(dbPayment.PaidAt);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
