using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho Nhóm H3 (BUG-H06):
/// - Hoàn tiền 1 phần khi vẫn còn refund Pending khác chỉ chuyển Payment sang PartiallyRefunded.
/// - Trả hàng 1 phần (1/3 SP) giữ SellerOrder ở Delivered; trả đủ 3/3 SP mới chuyển SellerOrder sang Returned.
/// </summary>
public class ReturnRefundHighBugsIntegrationTests
{
    private sealed class StubAdmin(long userId) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => [RoleNames.Admin];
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
    public async Task RefundComplete_PartialThenFullReturn_UpdatesPaymentAndSellerOrderAccurately_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var userId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var sellerId = await context.Sellers.AsNoTracking().Select(s => s.SellerId).FirstAsync();
            var warehouseId = await context.Warehouses.AsNoTracking().Select(w => w.WarehouseId).FirstAsync();
            var variant = await context.ProductVariants.AsNoTracking().Include(v => v.Product).FirstAsync();
            var now = DateTime.UtcNow;

            var order = new Order
            {
                CustomerId = userId,
                OrderCode = $"ORD-H06-{Guid.NewGuid():N}"[..24],
                IdempotencyKey = $"idem-h06-{Guid.NewGuid():N}",
                RecipientName = "Test H06",
                RecipientPhone = "0900000066",
                ShippingProvince = "HN",
                ShippingDistrict = "CG",
                ShippingWard = "DV",
                ShippingStreetAddress = "1 H06",
                Subtotal = 300_000m,
                TotalAmount = 300_000m,
                OrderStatus = OrderStatuses.Completed,
                CreatedAt = now
            };
            var so = new SellerOrder
            {
                Order = order,
                SellerId = sellerId,
                WarehouseId = warehouseId,
                Subtotal = 300_000m,
                Status = SellerOrderStatuses.Delivered,
                CreatedAt = now
            };
            var oi = new OrderItem
            {
                SellerOrder = so,
                VariantId = variant.VariantId,
                ProductNameSnapshot = variant.Product.ProductName,
                SKUSnapshot = variant.SKU,
                UnitPrice = 100_000m,
                Quantity = 3
            };
            so.Items.Add(oi);
            order.SellerOrders.Add(so);
            var payment = new Payment
            {
                Order = order,
                PaymentMethod = PaymentMethods.BankTransfer,
                Amount = 300_000m,
                PaymentStatus = PaymentStatuses.Paid,
                PaidAt = now,
                CreatedAt = now
            };
            order.Payments.Add(payment);
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            var rr1 = new ReturnRequest
            {
                SellerOrderId = so.SellerOrderId,
                CustomerId = userId,
                RequestCode = $"RT-H06A-{Guid.NewGuid():N}"[..24],
                Reason = "Trả 1/3 SP",
                Status = ReturnStatuses.Inspected,
                CreatedAt = now,
                Items = [new ReturnRequestItem { OrderItemId = oi.OrderItemId, Quantity = 1, InspectionResult = InspectionResults.Good, InspectedBy = userId, InspectedAt = now }]
            };
            var rr2 = new ReturnRequest
            {
                SellerOrderId = so.SellerOrderId,
                CustomerId = userId,
                RequestCode = $"RT-H06B-{Guid.NewGuid():N}"[..24],
                Reason = "Trả 2/3 SP còn lại",
                Status = ReturnStatuses.Inspected,
                CreatedAt = now,
                Items = [new ReturnRequestItem { OrderItemId = oi.OrderItemId, Quantity = 2, InspectionResult = InspectionResults.Good, InspectedBy = userId, InspectedAt = now }]
            };
            context.ReturnRequests.AddRange(rr1, rr2);
            await context.SaveChangesAsync();

            var refund1 = new Refund
            {
                PaymentId = payment.PaymentId,
                SellerOrderId = so.SellerOrderId,
                ReturnRequestId = rr1.ReturnRequestId,
                Amount = 100_000m,
                Reason = "Hoàn đợt 1",
                RefundStatus = RefundStatuses.Approved,
                ApprovedBy = userId,
                CreatedAt = now
            };
            var refund2 = new Refund
            {
                PaymentId = payment.PaymentId,
                SellerOrderId = so.SellerOrderId,
                ReturnRequestId = rr2.ReturnRequestId,
                Amount = 200_000m,
                Reason = "Hoàn đợt 2",
                RefundStatus = RefundStatuses.Approved,
                ApprovedBy = userId,
                CreatedAt = now
            };
            context.Refunds.AddRange(refund1, refund2);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var refundService = new RefundService(
                new RefundRepository(context),
                new UnitOfWork(context),
                new StubAdmin(userId),
                new RefundQueryValidator(),
                new RejectRefundRequestValidator());

            // Hoàn tất đợt 1 (100k/300k, 1/3 SP) -> Payment = PartiallyRefunded, SellerOrder giữ Delivered
            await refundService.CompleteAsync(refund1.RefundId);
            context.ChangeTracker.Clear();

            var after1Pay = await context.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == payment.PaymentId);
            var after1So = await context.SellerOrders.AsNoTracking().SingleAsync(s => s.SellerOrderId == so.SellerOrderId);
            Assert.Equal(PaymentStatuses.PartiallyRefunded, after1Pay.PaymentStatus);
            Assert.Equal(SellerOrderStatuses.Delivered, after1So.Status);

            // Hoàn tất đợt 2 (tổng 300k/300k, 3/3 SP) -> Payment = Refunded, SellerOrder = Returned
            await refundService.CompleteAsync(refund2.RefundId);
            context.ChangeTracker.Clear();

            var after2Pay = await context.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == payment.PaymentId);
            var after2So = await context.SellerOrders.AsNoTracking().SingleAsync(s => s.SellerOrderId == so.SellerOrderId);
            Assert.Equal(PaymentStatuses.Refunded, after2Pay.PaymentStatus);
            Assert.Equal(SellerOrderStatuses.Returned, after2So.Status);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
