using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-C05:
/// Ngăn nhân bản tồn kho khi payload nhận điều chuyển gửi trùng TransferDetailId.
/// </summary>
public class StockTransferReceiveIntegrationTests
{
    private sealed class MutableActor(long userId, params string[] roles) : ICurrentUser
    {
        public long? UserId { get; set; } = userId;
        public IReadOnlyList<string> Roles { get; set; } = roles;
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
    public async Task ReceiveAsync_DuplicateTransferDetailId_RejectedAndDoesNotInflateDestinationInventory_OnRealMySql()
    {
        await using var context = CreateRealMySqlContext();
        Assert.True(await context.Database.CanConnectAsync(), "Cần MySQL 8.0 hoạt động.");

        await using var tx = await context.Database.BeginTransactionAsync();
        try
        {
            var userIds = await context.Users.AsNoTracking()
                .OrderBy(u => u.UserId)
                .Select(u => u.UserId)
                .Take(2)
                .ToListAsync();
            Assert.True(userIds.Count >= 2, "Cần ít nhất 2 người dùng trong DB.");
            var creatorId = userIds[0];
            var approverId = userIds[1];

            // Tìm 1 dòng tồn kho khả dụng >= 3 để xuất điều chuyển thật
            var sourceInv = await context.Inventories.AsNoTracking()
                .Where(i => (i.QuantityOnHand - i.QuantityReserved) >= 3)
                .OrderByDescending(i => i.QuantityOnHand - i.QuantityReserved)
                .FirstOrDefaultAsync();
            Assert.NotNull(sourceInv);

            // Tạo kho đích tạm thời trong transaction rollback để không phụ thuộc seed
            var dstWarehouse = new Warehouse
            {
                WarehouseName = $"TEST-C05-DST-{Guid.NewGuid():N}"[..24],
                WarehouseType = WarehouseTypes.Platform,
                Address = "Test C05 Destination",
                IsActive = true
            };
            context.Warehouses.Add(dstWarehouse);
            await context.SaveChangesAsync();

            var dstLocation = new WarehouseLocation
            {
                WarehouseId = dstWarehouse.WarehouseId,
                LocationCode = "C05-DST-A1",
                StorageType = "Standard",
                IsSellable = true,
                IsActive = true
            };
            context.WarehouseLocations.Add(dstLocation);
            await context.SaveChangesAsync();

            var uow = new UnitOfWork(context);
            var actor = new MutableActor(creatorId, RoleNames.Admin, RoleNames.WarehouseManager);
            var ledger = new InventoryLedgerService(
                new InventoryRepository(context),
                uow,
                actor,
                new InventoryQueryValidator(),
                new StockMovementQueryValidator());

            var transferService = new StockTransferService(
                new StockTransferRepository(context),
                ledger,
                uow,
                actor,
                new CreateStockTransferRequestValidator(),
                new ReceiveStockTransferRequestValidator());

            var created = await transferService.CreateAsync(new CreateStockTransferRequestDto
            {
                SourceWarehouseId = sourceInv.WarehouseId,
                DestinationWarehouseId = dstWarehouse.WarehouseId,
                Note = "TEST-C05-DUP",
                Items =
                [
                    new CreateStockTransferItemDto
                    {
                        VariantId = sourceInv.VariantId,
                        SourceLocationId = sourceInv.LocationId,
                        DestinationLocationId = dstLocation.LocationId,
                        Quantity = 3
                    }
                ]
            });

            actor.UserId = approverId;
            await transferService.ApproveAsync(created.TransferId);
            await transferService.DispatchAsync(created.TransferId);

            var detailId = created.Details[0].TransferDetailId;

            // Gửi trùng TransferDetailId 3 lần -> phải bị chặn, kho đích không được cộng tồn
            await Assert.ThrowsAsync<ValidationException>(() => transferService.ReceiveAsync(created.TransferId, new ReceiveStockTransferRequestDto
            {
                Items =
                [
                    new ReceiveStockTransferItemDto { TransferDetailId = detailId, ReceivedQuantity = 3 },
                    new ReceiveStockTransferItemDto { TransferDetailId = detailId, ReceivedQuantity = 3 },
                    new ReceiveStockTransferItemDto { TransferDetailId = detailId, ReceivedQuantity = 3 }
                ]
            }));

            var dstQtyAfterRejected = await context.Inventories.AsNoTracking()
                .Where(i => i.LocationId == dstLocation.LocationId && i.VariantId == sourceInv.VariantId)
                .Select(i => (int?)i.QuantityOnHand)
                .FirstOrDefaultAsync() ?? 0;
            Assert.Equal(0, dstQtyAfterRejected);

            // Gửi payload hợp lệ (1 dòng duy nhất) -> thành công và kho đích nhận đúng +3
            var received = await transferService.ReceiveAsync(created.TransferId, new ReceiveStockTransferRequestDto
            {
                Items = [new ReceiveStockTransferItemDto { TransferDetailId = detailId, ReceivedQuantity = 3 }]
            });
            Assert.Equal(StockTransferStatuses.Received, received.Status);

            var dstQtyAfterValid = await context.Inventories.AsNoTracking()
                .Where(i => i.LocationId == dstLocation.LocationId && i.VariantId == sourceInv.VariantId)
                .Select(i => i.QuantityOnHand)
                .SingleAsync();
            Assert.Equal(3, dstQtyAfterValid);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
