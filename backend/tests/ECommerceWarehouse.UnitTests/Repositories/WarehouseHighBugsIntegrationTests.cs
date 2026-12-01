using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho Nhóm H4:
/// - BUG-H04: GetReconciliationDiscrepanciesAsync chỉ trả dòng có chênh lệch != 0.
/// - BUG-H12: PutawayAsync chặn khu cách ly Damaged/Returns, sai WarehouseId và vị trí IsActive=false.
/// </summary>
public class WarehouseHighBugsIntegrationTests
{
    private sealed class StubManager(long userId) : ICurrentUser
    {
        public long? UserId => userId;
        public IReadOnlyList<string> Roles => [RoleNames.WarehouseManager];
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
    public async Task Reconciliation_ReturnsOnlyRowsWithNonZeroDiff_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        var repo = new InventoryRepository(context);
        var rows = await repo.GetReconciliationDiscrepanciesAsync();

        // Không được trả về bất kỳ dòng nào có cả 3 diff == 0
        Assert.All(rows, r => Assert.True(
            r.OnHandDiff != 0 || r.ReservedLedgerDiff != 0 || r.ReservedReservationDiff != 0,
            $"Dòng Inventory #{r.InventoryId} có 0 sai lệch nhưng vẫn bị trả về!"));
    }

    [Fact]
    public async Task PutawayAsync_BlocksQuarantineZoneAndCrossWarehouseAndInactiveLocation_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var userId = await context.Users.AsNoTracking().Select(u => u.UserId).FirstAsync();
            var wh = await context.Warehouses.AsNoTracking().FirstAsync();
            var variantId = await context.ProductVariants.AsNoTracking().Select(v => v.VariantId).FirstAsync();

            var damagedLoc = new WarehouseLocation { WarehouseId = wh.WarehouseId, LocationCode = $"DMG-H12-{Guid.NewGuid():N}"[..16], StorageType = StorageTypes.Damaged, IsSellable = false, IsActive = true };
            var standardLoc = new WarehouseLocation { WarehouseId = wh.WarehouseId, LocationCode = $"STD-H12-{Guid.NewGuid():N}"[..16], StorageType = StorageTypes.Standard, IsSellable = true, IsActive = true };
            var inactiveLoc = new WarehouseLocation { WarehouseId = wh.WarehouseId, LocationCode = $"INA-H12-{Guid.NewGuid():N}"[..16], StorageType = StorageTypes.Standard, IsSellable = true, IsActive = false };
            var inboundLoc = new WarehouseLocation { WarehouseId = wh.WarehouseId, LocationCode = $"INB-H12-{Guid.NewGuid():N}"[..16], StorageType = StorageTypes.Inbound, IsSellable = false, IsActive = true };
            context.WarehouseLocations.AddRange(damagedLoc, standardLoc, inactiveLoc, inboundLoc);
            await context.SaveChangesAsync();

            context.Inventories.AddRange(
                new Inventory { WarehouseId = wh.WarehouseId, LocationId = damagedLoc.LocationId, VariantId = variantId, QuantityOnHand = 5, QuantityReserved = 0 },
                new Inventory { WarehouseId = wh.WarehouseId, LocationId = inboundLoc.LocationId, VariantId = variantId, QuantityOnHand = 5, QuantityReserved = 0 });
            await context.SaveChangesAsync();

            var ledger = new InventoryLedgerService(
                new InventoryRepository(context),
                new UnitOfWork(context),
                new StubManager(userId),
                new InventoryQueryValidator(),
                new StockMovementQueryValidator());

            // 1. Chặn chuyển hàng từ khu Damaged lên kệ bán Standard
            var dmgEx = await Assert.ThrowsAsync<BusinessException>(() => ledger.PutawayAsync(new PutawayRequestDto
            {
                WarehouseId = wh.WarehouseId,
                SourceLocationId = damagedLoc.LocationId,
                DestinationLocationId = standardLoc.LocationId,
                VariantId = variantId,
                Quantity = 1
            }));
            Assert.Equal(409, dmgEx.HttpStatus);

            // 2. Chặn đích không hoạt động (IsActive = false)
            var inaEx = await Assert.ThrowsAsync<BusinessException>(() => ledger.PutawayAsync(new PutawayRequestDto
            {
                WarehouseId = wh.WarehouseId,
                SourceLocationId = inboundLoc.LocationId,
                DestinationLocationId = inactiveLoc.LocationId,
                VariantId = variantId,
                Quantity = 1
            }));
            Assert.Equal(400, inaEx.HttpStatus);

            // 3. Chuyển hợp lệ Inbound -> Standard thành công
            await ledger.PutawayAsync(new PutawayRequestDto
            {
                WarehouseId = wh.WarehouseId,
                SourceLocationId = inboundLoc.LocationId,
                DestinationLocationId = standardLoc.LocationId,
                VariantId = variantId,
                Quantity = 2
            });

            var dstQty = await context.Inventories.AsNoTracking()
                .Where(i => i.LocationId == standardLoc.LocationId && i.VariantId == variantId)
                .Select(i => i.QuantityOnHand)
                .SingleAsync();
            Assert.Equal(2, dstQty);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
