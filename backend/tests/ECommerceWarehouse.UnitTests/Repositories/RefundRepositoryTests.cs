using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp EF Core + MySQL thật (chạy trong transaction rollback, không lưu dữ liệu rác)
/// để tái hiện và xác minh sửa lỗi BUG-C01: vòng lặp Include 'Payment->Refunds' trên AsNoTracking().
/// </summary>
public class RefundRepositoryTests
{
    private sealed class StubAdminUser(long userId) : ICurrentUser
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
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            return envConn;
        }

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

        throw new InvalidOperationException("Không tìm thấy ConnectionStrings:DefaultConnection cho kiểm thử tích hợp MySQL.");
    }

    [Fact]
    public async Task GetDtoByIdAsync_OnRealMySql_ProjectsRefundDtoWithoutNoTrackingCycleException()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động để chạy kiểm thử tích hợp BUG-C01.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var customerId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

            var order = new Order
            {
                CustomerId = customerId,
                OrderCode = $"ORD-C01-{suffix}",
                RecipientName = "Test C01",
                RecipientPhone = "0912345678",
                ShippingProvince = "Hà Nội",
                ShippingDistrict = "Cầu Giấy",
                ShippingWard = "Mai Dịch",
                ShippingStreetAddress = "1 Test Street",
                Subtotal = 200_000m,
                ShippingFee = 0m,
                DiscountAmount = 0m,
                TotalAmount = 200_000m,
                OrderStatus = OrderStatuses.Confirmed
            };
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            var payment = new Payment
            {
                OrderId = order.OrderId,
                PaymentMethod = PaymentMethods.BankTransfer,
                Amount = 200_000m,
                PaymentStatus = PaymentStatuses.Paid,
                TransactionCode = $"TX-C01-{suffix}",
                PaidAt = DateTime.UtcNow
            };
            context.Payments.Add(payment);
            await context.SaveChangesAsync();

            var refund = new Refund
            {
                PaymentId = payment.PaymentId,
                Amount = 80_000m,
                Reason = "Integration test C01",
                RefundStatus = RefundStatuses.Pending
            };
            context.Refunds.Add(refund);
            await context.SaveChangesAsync();

            var repo = new RefundRepository(context);

            // Trước khi sửa BUG-C01: ném InvalidOperationException 'Payment->Refunds' cycle trên AsNoTracking()
            var dto = await repo.GetDtoByIdAsync(refund.RefundId);

            Assert.NotNull(dto);
            Assert.Equal(refund.RefundId, dto.RefundId);
            Assert.Equal(payment.PaymentId, dto.PaymentId);
            Assert.Equal(order.OrderId, dto.OrderId);
            Assert.Equal(order.OrderCode, dto.OrderCode);
            Assert.Equal(200_000m, dto.PaymentAmount);
            Assert.Equal(0m, dto.TotalRefundedOnPayment);
            Assert.Equal(80_000m, dto.Amount);
            Assert.Equal(RefundStatuses.Pending, dto.RefundStatus);
            Assert.Null(dto.ReturnRequestId);
            Assert.Null(dto.ReturnRequestCode);

            var paged = await repo.GetPagedAsync(new RefundQueryDto { Status = RefundStatuses.Pending, Page = 1, PageSize = 50 });
            Assert.Contains(paged.Items, x => x.RefundId == refund.RefundId && x.TotalRefundedOnPayment == 0m);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task RefundService_ApproveCompleteReject_OnRealMySql_ReturnsAccurateDtosWithout500()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động để chạy kiểm thử tích hợp BUG-C01.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var userId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

            var order = new Order
            {
                CustomerId = userId,
                OrderCode = $"ORD-C01F-{suffix}",
                RecipientName = "Test C01 Flow",
                RecipientPhone = "0912345678",
                ShippingProvince = "Hà Nội",
                ShippingDistrict = "Đống Đa",
                ShippingWard = "Láng Hạ",
                ShippingStreetAddress = "2 Test Street",
                Subtotal = 300_000m,
                ShippingFee = 0m,
                DiscountAmount = 0m,
                TotalAmount = 300_000m,
                OrderStatus = OrderStatuses.Confirmed
            };
            context.Orders.Add(order);
            await context.SaveChangesAsync();

            var payment = new Payment
            {
                OrderId = order.OrderId,
                PaymentMethod = PaymentMethods.BankTransfer,
                Amount = 300_000m,
                PaymentStatus = PaymentStatuses.Paid,
                TransactionCode = $"TX-C01F-{suffix}",
                PaidAt = DateTime.UtcNow
            };
            context.Payments.Add(payment);
            await context.SaveChangesAsync();

            var refund1 = new Refund
            {
                PaymentId = payment.PaymentId,
                Amount = 100_000m,
                Reason = "Partial refund 1",
                RefundStatus = RefundStatuses.Pending
            };
            var refund2 = new Refund
            {
                PaymentId = payment.PaymentId,
                Amount = 50_000m,
                Reason = "Partial refund 2",
                RefundStatus = RefundStatuses.Pending
            };
            context.Refunds.AddRange(refund1, refund2);
            await context.SaveChangesAsync();

            var repo = new RefundRepository(context);
            var uow = new UnitOfWork(context);
            var service = new RefundService(
                repo,
                uow,
                new StubAdminUser(userId),
                new RefundQueryValidator(),
                new RejectRefundRequestValidator());

            // 1. Approve refund1 -> không còn crash 500
            var approved = await service.ApproveAsync(refund1.RefundId);
            Assert.Equal(RefundStatuses.Approved, approved.RefundStatus);
            Assert.Equal(userId, approved.ApprovedBy);
            Assert.Equal(0m, approved.TotalRefundedOnPayment);

            // 2. Complete refund1 -> TotalRefundedOnPayment = 100_000m
            var completed = await service.CompleteAsync(refund1.RefundId);
            Assert.Equal(RefundStatuses.Completed, completed.RefundStatus);
            Assert.Equal(100_000m, completed.TotalRefundedOnPayment);
            Assert.NotNull(completed.ProcessedAt);

            // 3. Reject refund2 -> TotalRefundedOnPayment giữ nguyên 100_000m
            var rejected = await service.RejectAsync(refund2.RefundId, new RejectRefundRequestDto { Reason = "Từ chối kiểm thử C01" });
            Assert.Equal(RefundStatuses.Rejected, rejected.RefundStatus);
            Assert.Equal("Từ chối kiểm thử C01", rejected.Reason);
            Assert.Equal(100_000m, rejected.TotalRefundedOnPayment);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
