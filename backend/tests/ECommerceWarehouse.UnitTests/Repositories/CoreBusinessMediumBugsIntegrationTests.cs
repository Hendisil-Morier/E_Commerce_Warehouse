using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Customer;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho Nhóm M2:
/// - BUG-M04: UserAddressService đổi/xóa địa chỉ mặc định không vướng 1062 Duplicate entry trên UQ_UserAddresses_Default.
/// - BUG-M07: DashboardRepository.GetAdminDashboardAsync & GetSellerDashboardAsync loại trừ PendingPayment/DeliveryFailed/Returned.
/// </summary>
public class CoreBusinessMediumBugsIntegrationTests
{
    private sealed class StubCustomer(long userId) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => [RoleNames.Customer];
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
    public async Task UserAddressService_DefaultSwitchAndDelete_NoDuplicateKeyError_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var unique = Guid.NewGuid().ToString("N")[..8];
            var user = new ECommerceWarehouse.Domain.Entities.Identity.User
            {
                Username = $"addrm04_{unique}",
                FullName = "Address M04",
                Email = $"addrm04_{unique}@example.com",
                PasswordHash = "hash",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var service = new UserAddressService(
                new UnitOfWork(context),
                new StubCustomer(user.UserId),
                new CreateAddressRequestValidator(),
                new UpdateAddressRequestValidator());

            var a1 = await service.CreateAddressAsync(new CreateAddressRequestDto
            {
                RecipientName = "Addr 1",
                PhoneNumber = "0912345678",
                Province = "HN",
                District = "Ba Đình",
                Ward = "Kim Mã",
                StreetAddress = "1 Kim Mã",
                IsDefault = true
            });

            var a2 = await service.CreateAddressAsync(new CreateAddressRequestDto
            {
                RecipientName = "Addr 2",
                PhoneNumber = "0987654321",
                Province = "HCM",
                District = "Q1",
                Ward = "P1",
                StreetAddress = "2 Lê Lợi",
                IsDefault = true
            });

            await service.SetDefaultAddressAsync(a1.AddressId);
            await service.UpdateAddressAsync(a2.AddressId, new UpdateAddressRequestDto
            {
                RecipientName = "Addr 2 Upd",
                PhoneNumber = "0987654321",
                Province = "HCM",
                District = "Q1",
                Ward = "P1",
                StreetAddress = "3 Lê Lợi",
                IsDefault = true
            });

            // Xóa địa chỉ đang mặc định (a2) -> tự chuyển sang a1 không lỗi 1062
            await service.DeleteAddressAsync(a2.AddressId);

            var remaining = await context.UserAddresses.AsNoTracking()
                .Where(a => a.UserId == user.UserId)
                .ToListAsync();
            Assert.Single(remaining);
            Assert.Equal(a1.AddressId, remaining[0].AddressId);
            Assert.True(remaining[0].IsDefault);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task DashboardRepository_RevenueExcludesPendingPaymentDeliveryFailedAndReturned_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var repo = new DashboardRepository(context);
            var seller = await context.Sellers.AsNoTracking().FirstAsync();
            var customer = await context.Users.AsNoTracking().FirstAsync(u => u.UserId != seller.UserId);
            var warehouseId = await context.Warehouses.AsNoTracking().Select(w => w.WarehouseId).FirstAsync();

            var baseAdmin = await repo.GetAdminDashboardAsync();
            var baseSeller = await repo.GetSellerDashboardAsync(seller.SellerId, 5);

            Order BuildOrder(string tag, string status, decimal amount) => new()
            {
                CustomerId = customer.UserId,
                OrderCode = $"M07-{tag}-{Guid.NewGuid():N}"[..20],
                RecipientName = "M07",
                RecipientPhone = "0900000000",
                ShippingProvince = "HCM",
                ShippingDistrict = "Q1",
                ShippingWard = "P1",
                ShippingStreetAddress = "1 Test",
                Subtotal = amount,
                TotalAmount = amount,
                OrderStatus = status,
                CreatedAt = DateTime.UtcNow
            };

            var pendingPayOrder = BuildOrder("PP", OrderStatuses.PendingPayment, 111_000m);
            var failedOrder = BuildOrder("FL", OrderStatuses.Completed, 222_000m);
            var returnedOrder = BuildOrder("RT", OrderStatuses.Completed, 333_000m);
            var deliveredOrder = BuildOrder("OK", OrderStatuses.Completed, 444_000m);
            context.Orders.AddRange(pendingPayOrder, failedOrder, returnedOrder, deliveredOrder);
            await context.SaveChangesAsync();

            context.SellerOrders.AddRange(
                new SellerOrder { OrderId = pendingPayOrder.OrderId, SellerId = seller.SellerId, WarehouseId = warehouseId, Subtotal = 111_000m, Status = SellerOrderStatuses.Pending, CreatedAt = DateTime.UtcNow },
                new SellerOrder { OrderId = failedOrder.OrderId, SellerId = seller.SellerId, WarehouseId = warehouseId, Subtotal = 222_000m, Status = SellerOrderStatuses.DeliveryFailed, CreatedAt = DateTime.UtcNow },
                new SellerOrder { OrderId = returnedOrder.OrderId, SellerId = seller.SellerId, WarehouseId = warehouseId, Subtotal = 333_000m, Status = SellerOrderStatuses.Returned, CreatedAt = DateTime.UtcNow },
                new SellerOrder { OrderId = deliveredOrder.OrderId, SellerId = seller.SellerId, WarehouseId = warehouseId, Subtotal = 444_000m, Status = SellerOrderStatuses.Delivered, CreatedAt = DateTime.UtcNow });
            await context.SaveChangesAsync();

            var afterAdmin = await repo.GetAdminDashboardAsync();
            var afterSeller = await repo.GetSellerDashboardAsync(seller.SellerId, 5);

            Assert.Equal(444_000m, afterAdmin.TotalRevenue - baseAdmin.TotalRevenue);
            Assert.Equal(444_000m, afterSeller.TotalRevenue - baseSeller.TotalRevenue);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
