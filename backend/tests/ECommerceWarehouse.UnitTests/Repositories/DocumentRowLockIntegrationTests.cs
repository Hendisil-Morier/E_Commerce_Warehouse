using System.Text.Json;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback, 0 dữ liệu ghi thật) cho BUG-C07:
/// 1) Xác nhận cả 6 phương thức GetByIdWithDetailsForUpdateAsync sinh SQL SELECT ... FOR UPDATE hợp lệ
///    (không lỗi subquery Pomelo) và load đầy đủ navigation.
/// 2) Mở 2 kết nối MySQL 8.0 độc lập xác nhận InnoDB X-lock thực sự chặn giao dịch đồng thời trên cùng chứng từ.
/// </summary>
public class DocumentRowLockIntegrationTests
{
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
    public async Task AllSixRepositories_GetByIdWithDetailsForUpdateAsync_ExecuteCleanForUpdateAndLoadNavigations_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var userId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var sellerId = await context.Sellers.AsNoTracking().Select(s => s.SellerId).FirstAsync();
            var loc = await context.WarehouseLocations.AsNoTracking().FirstAsync();
            var variant = await context.ProductVariants.AsNoTracking().Include(v => v.Product).FirstAsync();

            var dstWh = new Warehouse
            {
                WarehouseName = $"TEST-C07-WH-{Guid.NewGuid():N}"[..24],
                WarehouseType = WarehouseTypes.Platform,
                Address = "Test C07",
                IsActive = true
            };
            context.Warehouses.Add(dstWh);
            await context.SaveChangesAsync();

            var dstLoc = new WarehouseLocation
            {
                WarehouseId = dstWh.WarehouseId,
                LocationCode = "C07-DST-1",
                StorageType = "Standard",
                IsSellable = true,
                IsActive = true
            };
            context.WarehouseLocations.Add(dstLoc);
            await context.SaveChangesAsync();

            var now = DateTime.UtcNow;

            // 1. InventoryReceipt
            var receipt = new InventoryReceipt
            {
                WarehouseId = loc.WarehouseId,
                ReceiptType = ReceiptTypes.SellerInbound,
                SenderSellerId = sellerId,
                ReceiptCode = $"PN-C07-{Guid.NewGuid():N}"[..24],
                Status = ReceiptStatuses.Draft,
                CreatedBy = userId,
                CreatedAt = now,
                Details = [new ReceiptDetail { WarehouseId = loc.WarehouseId, VariantId = variant.VariantId, LocationId = loc.LocationId, Quantity = 2 }]
            };
            context.InventoryReceipts.Add(receipt);

            // 2. Order + SellerOrder + Payment + Issue + Return + Refund
            var order = new Order
            {
                CustomerId = userId,
                OrderCode = $"ORD-C07-{Guid.NewGuid():N}"[..24],
                IdempotencyKey = $"idem-c07-{Guid.NewGuid():N}",
                RecipientName = "Test C07",
                RecipientPhone = "0900000007",
                ShippingProvince = "HN",
                ShippingDistrict = "CG",
                ShippingWard = "DV",
                ShippingStreetAddress = "1 C07",
                Subtotal = 100_000m,
                ShippingFee = 0m,
                DiscountAmount = 0m,
                TotalAmount = 100_000m,
                OrderStatus = OrderStatuses.Confirmed,
                CreatedAt = now
            };
            var so = new SellerOrder
            {
                Order = order,
                SellerId = sellerId,
                WarehouseId = loc.WarehouseId,
                Subtotal = 100_000m,
                Status = SellerOrderStatuses.Delivered,
                CreatedAt = now
            };
            var oi = new OrderItem
            {
                SellerOrder = so,
                VariantId = variant.VariantId,
                ProductNameSnapshot = variant.Product.ProductName,
                SKUSnapshot = variant.SKU,
                UnitPrice = 50_000m,
                Quantity = 2
            };
            so.Items.Add(oi);
            order.SellerOrders.Add(so);
            var payment = new Payment
            {
                Order = order,
                PaymentMethod = PaymentMethods.BankTransfer,
                Amount = 100_000m,
                PaymentStatus = PaymentStatuses.Paid,
                PaidAt = now,
                CreatedAt = now
            };
            order.Payments.Add(payment);
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            var issue = new InventoryIssue
            {
                WarehouseId = loc.WarehouseId,
                SellerOrderId = so.SellerOrderId,
                IssueCode = $"PX-C07-{Guid.NewGuid():N}"[..24],
                IssueType = IssueTypes.OrderFulfillment,
                Status = IssueStatuses.Packed,
                CreatedBy = userId,
                CreatedAt = now,
                Details = [new IssueDetail { WarehouseId = loc.WarehouseId, VariantId = variant.VariantId, LocationId = loc.LocationId, Quantity = 2, PickedQuantity = 2 }]
            };
            context.InventoryIssues.Add(issue);

            var transfer = new StockTransfer
            {
                SourceWarehouseId = loc.WarehouseId,
                DestinationWarehouseId = dstWh.WarehouseId,
                TransferCode = $"TRF-C07-{Guid.NewGuid():N}"[..24],
                Status = StockTransferStatuses.Draft,
                CreatedBy = userId,
                CreatedAt = now,
                Details = [new StockTransferDetail { VariantId = variant.VariantId, SourceLocationId = loc.LocationId, DestinationLocationId = dstLoc.LocationId, Quantity = 1 }]
            };
            context.StockTransfers.Add(transfer);

            var count = new StockCount
            {
                WarehouseId = loc.WarehouseId,
                CountCode = $"KK-C07-{Guid.NewGuid():N}"[..24],
                Status = StockCountStatuses.PendingApproval,
                CreatedBy = userId,
                CreatedAt = now,
                Details = [new StockCountDetail { WarehouseId = loc.WarehouseId, LocationId = loc.LocationId, VariantId = variant.VariantId, SystemQuantity = 5, CountedQuantity = 5 }]
            };
            context.StockCounts.Add(count);

            var rr = new ReturnRequest
            {
                SellerOrderId = so.SellerOrderId,
                CustomerId = userId,
                RequestCode = $"RT-C07-{Guid.NewGuid():N}"[..24],
                Reason = "Test C07",
                Status = ReturnStatuses.Approved,
                CreatedAt = now,
                Items = [new ReturnRequestItem { OrderItemId = oi.OrderItemId, Quantity = 1, InspectionResult = InspectionResults.Pending }]
            };
            context.ReturnRequests.Add(rr);
            await context.SaveChangesAsync();

            var refund = new Refund
            {
                PaymentId = payment.PaymentId,
                SellerOrderId = so.SellerOrderId,
                ReturnRequestId = rr.ReturnRequestId,
                Amount = 50_000m,
                Reason = "Test C07",
                RefundStatus = RefundStatuses.Pending,
                CreatedAt = now
            };
            context.Refunds.Add(refund);
            await context.SaveChangesAsync();

            context.ChangeTracker.Clear();

            var lockedReceipt = await new ReceiptRepository(context).GetByIdWithDetailsForUpdateAsync(receipt.ReceiptId);
            Assert.NotNull(lockedReceipt);
            Assert.Single(lockedReceipt!.Details);

            var lockedIssue = await new InventoryIssueRepository(context).GetByIdWithDetailsForUpdateAsync(issue.IssueId);
            Assert.NotNull(lockedIssue);
            Assert.Single(lockedIssue!.Details);
            Assert.NotNull(lockedIssue.Details.First().Variant);
            Assert.NotNull(lockedIssue.SellerOrder);
            Assert.NotNull(lockedIssue.SellerOrder!.Order);

            var lockedTransfer = await new StockTransferRepository(context).GetByIdWithDetailsForUpdateAsync(transfer.TransferId);
            Assert.NotNull(lockedTransfer);
            Assert.Single(lockedTransfer!.Details);

            var lockedCount = await new StockCountRepository(context).GetByIdWithDetailsForUpdateAsync(count.StockCountId);
            Assert.NotNull(lockedCount);
            Assert.Single(lockedCount!.Details);

            var lockedReturn = await new ReturnRepository(context).GetByIdWithDetailsForUpdateAsync(rr.ReturnRequestId);
            Assert.NotNull(lockedReturn);
            Assert.Single(lockedReturn!.Items);
            Assert.NotNull(lockedReturn.Items.First().OrderItem);
            Assert.NotNull(lockedReturn.SellerOrder);
            Assert.NotEmpty(lockedReturn.SellerOrder.Order.Payments);

            var lockedRefund = await new RefundRepository(context).GetByIdWithDetailsForUpdateAsync(refund.RefundId);
            Assert.NotNull(lockedRefund);
            Assert.NotNull(lockedRefund!.Payment);
            Assert.NotNull(lockedRefund.ReturnRequest);
            Assert.NotNull(lockedRefund.ReturnRequest!.SellerOrder);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task TwoIndependentMySqlConnections_ForUpdateBlocksSecondTransaction_WithoutWritingData()
    {
        await using var ctx1 = CreateRealMySqlContext();
        await using var ctx2 = CreateRealMySqlContext();
        Assert.True(await ctx1.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        var existingReceiptId = await ctx1.InventoryReceipts.AsNoTracking()
            .Select(r => (long?)r.ReceiptId)
            .FirstOrDefaultAsync();
        var existingIssueId = await ctx1.InventoryIssues.AsNoTracking()
            .Select(i => (long?)i.IssueId)
            .FirstOrDefaultAsync();
        Assert.True(existingReceiptId.HasValue || existingIssueId.HasValue, "Cần ít nhất 1 chứng từ seed trong DB để kiểm chứng khóa InnoDB.");

        await using var tx1 = await ctx1.Database.BeginTransactionAsync();
        await using var tx2 = await ctx2.Database.BeginTransactionAsync();
        try
        {
            await ctx2.Database.ExecuteSqlRawAsync("SET SESSION innodb_lock_wait_timeout = 1;");

            if (existingReceiptId.HasValue)
            {
                var locked1 = await new ReceiptRepository(ctx1).GetByIdWithDetailsForUpdateAsync(existingReceiptId.Value);
                Assert.NotNull(locked1);

                var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
                    new ReceiptRepository(ctx2).GetByIdWithDetailsForUpdateAsync(existingReceiptId.Value));
                var mysqlEx = ex as MySqlException ?? ex.InnerException as MySqlException;
                Assert.NotNull(mysqlEx);
                Assert.Equal(MySqlErrorCode.LockWaitTimeout, mysqlEx!.ErrorCode);
            }
            else
            {
                var locked1 = await new InventoryIssueRepository(ctx1).GetByIdWithDetailsForUpdateAsync(existingIssueId!.Value);
                Assert.NotNull(locked1);

                var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
                    new InventoryIssueRepository(ctx2).GetByIdWithDetailsForUpdateAsync(existingIssueId.Value));
                var mysqlEx = ex as MySqlException ?? ex.InnerException as MySqlException;
                Assert.NotNull(mysqlEx);
                Assert.Equal(MySqlErrorCode.LockWaitTimeout, mysqlEx!.ErrorCode);
            }
        }
        finally
        {
            await tx2.RollbackAsync();
            await tx1.RollbackAsync();
        }
    }
}
