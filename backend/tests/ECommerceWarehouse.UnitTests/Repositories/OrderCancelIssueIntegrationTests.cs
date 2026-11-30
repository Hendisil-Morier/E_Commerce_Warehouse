using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-C06:
/// Khi hủy Order hoặc SellerOrder sau khi đã sinh phiếu xuất kho (InventoryIssue),
/// phiếu xuất phải tự động bị hủy và IssueService không được phép xuất kho cướp giữ chỗ.
/// </summary>
public class OrderCancelIssueIntegrationTests
{
    private sealed class StubActor(long userId, long? sellerId, params string[] roles) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => roles;
        public long? SellerId => sellerId;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => Roles.Contains(role);
        public Task<long?> GetSellerIdAsync(CancellationToken cancellationToken = default) => Task.FromResult(sellerId);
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
    public async Task CancelOrder_CancelsLinkedInventoryIssue_AndBlocksDispatch_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var customerId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var seller = await context.Sellers.AsNoTracking().FirstAsync();

            var inv = await context.Inventories.AsNoTracking()
                .Where(i => (i.QuantityOnHand - i.QuantityReserved) >= 2)
                .OrderByDescending(i => i.QuantityOnHand - i.QuantityReserved)
                .FirstAsync();
            var variant = await context.ProductVariants.AsNoTracking()
                .Include(v => v.Product)
                .FirstAsync(v => v.VariantId == inv.VariantId);

            var now = DateTime.UtcNow;
            var initialReserved = inv.QuantityReserved;

            // Tạo đơn COD đã xác nhận + reservation + phiếu xuất kho đang Picking
            var order = new Order
            {
                CustomerId = customerId,
                OrderCode = $"TEST-C06-{Guid.NewGuid():N}"[..24],
                IdempotencyKey = $"idem-c06-{Guid.NewGuid():N}",
                RecipientName = "Test C06",
                RecipientPhone = "0900000006",
                ShippingProvince = "HN",
                ShippingDistrict = "CG",
                ShippingWard = "DV",
                ShippingStreetAddress = "1 C06",
                Subtotal = 100_000m,
                ShippingFee = 0m,
                DiscountAmount = 0m,
                TotalAmount = 100_000m,
                OrderStatus = OrderStatuses.Confirmed,
                CreatedAt = now
            };
            var sellerOrder = new SellerOrder
            {
                Order = order,
                SellerId = seller.SellerId,
                WarehouseId = inv.WarehouseId,
                Subtotal = 100_000m,
                Status = SellerOrderStatuses.Preparing,
                CreatedAt = now
            };
            var orderItem = new OrderItem
            {
                SellerOrder = sellerOrder,
                VariantId = inv.VariantId,
                ProductNameSnapshot = variant.Product.ProductName,
                SKUSnapshot = variant.SKU,
                UnitPrice = 50_000m,
                Quantity = 2
            };
            sellerOrder.Items.Add(orderItem);
            order.SellerOrders.Add(sellerOrder);
            order.Payments.Add(new Payment
            {
                Order = order,
                PaymentMethod = PaymentMethods.COD,
                Amount = 100_000m,
                PaymentStatus = PaymentStatuses.Pending,
                CreatedAt = now
            });
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            var uow = new UnitOfWork(context);
            var customerActor = new StubActor(customerId, null, RoleNames.Customer);
            var ledger = new InventoryLedgerService(
                new InventoryRepository(context),
                uow,
                customerActor,
                new InventoryQueryValidator(),
                new StockMovementQueryValidator());

            await ledger.ReserveStockAtomicAsync(inv.InventoryId, 2, orderItem.OrderItemId, customerId, "TEST-C06 reserve");

            var reservation = new StockReservation
            {
                OrderItemId = orderItem.OrderItemId,
                WarehouseId = inv.WarehouseId,
                LocationId = inv.LocationId,
                VariantId = inv.VariantId,
                Quantity = 2,
                Status = ReservationStatuses.Active,
                CreatedAt = now
            };
            context.StockReservations.Add(reservation);
            await context.SaveChangesAsync();

            var issue = new InventoryIssue
            {
                WarehouseId = inv.WarehouseId,
                SellerOrderId = sellerOrder.SellerOrderId,
                IssueCode = $"PX-C06-{Guid.NewGuid():N}"[..24],
                IssueType = IssueTypes.OrderFulfillment,
                Status = IssueStatuses.Packed,
                CreatedBy = seller.UserId,
                CreatedAt = now,
                Details =
                [
                    new IssueDetail
                    {
                        WarehouseId = inv.WarehouseId,
                        VariantId = inv.VariantId,
                        LocationId = inv.LocationId,
                        Quantity = 2,
                        PickedQuantity = 2,
                        ReservationId = reservation.ReservationId
                    }
                ]
            };
            context.InventoryIssues.Add(issue);
            await context.SaveChangesAsync();

            var orderRepo = new OrderRepository(context);
            var refundRepo = new RefundRepository(context);
            var issueRepo = new InventoryIssueRepository(context);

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

            await orderService.CancelMyOrderAsync(order.OrderId, new CancelOrderRequestDto { Reason = "Khách đổi ý C06" });

            var issueStatusAfterCancel = await context.InventoryIssues.AsNoTracking()
                .Where(i => i.IssueId == issue.IssueId)
                .Select(i => i.Status)
                .SingleAsync();
            Assert.Equal(IssueStatuses.Cancelled, issueStatusAfterCancel);

            var reservedAfterCancel = await context.Inventories.AsNoTracking()
                .Where(i => i.InventoryId == inv.InventoryId)
                .Select(i => i.QuantityReserved)
                .SingleAsync();
            Assert.Equal(initialReserved, reservedAfterCancel);

            var staffActor = new StubActor(seller.UserId, seller.SellerId, RoleNames.WarehouseStaff);
            var issueService = new IssueService(
                issueRepo,
                orderRepo,
                ledger,
                uow,
                staffActor,
                new IssueQueryValidator(),
                new ScanIssueLineRequestValidator());

            var ex = await Assert.ThrowsAsync<BusinessException>(() => issueService.DispatchAsync(issue.IssueId));
            Assert.Equal(409, ex.HttpStatus);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
