using System.Text.Json;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Seller;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Validators.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.UnitTests.Repositories;

/// <summary>
/// Kiểm thử tích hợp trên MySQL 8.0 thật (trong transaction rollback) cho BUG-C04:
/// Chặn tự phê duyệt (Separation of Duties - 409 SELF_APPROVAL_NOT_ALLOWED) ở
/// StockCountService, StockTransferService và SettlementService; cho phép người khác duyệt thành công.
/// </summary>
public class SelfApprovalIntegrationTests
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
    public async Task StockCount_Transfer_Settlement_BlockSelfApproval_AndAllowOtherApprover_OnRealMySql()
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
            Assert.True(userIds.Count >= 2, "Cần ít nhất 2 người dùng trong DB để kiểm thử SoD.");
            var creatorId = userIds[0];
            var approverId = userIds[1];

            var warehouseLocations = await context.WarehouseLocations.AsNoTracking()
                .GroupBy(l => l.WarehouseId)
                .Select(g => new { WarehouseId = g.Key, LocationId = g.Min(x => x.LocationId) })
                .Take(2)
                .ToListAsync();
            Assert.True(warehouseLocations.Count >= 1, "Cần ít nhất 1 kho có vị trí trong DB.");

            var srcWhId = warehouseLocations[0].WarehouseId;
            var srcLocId = warehouseLocations[0].LocationId;
            long dstWhId;
            long dstLocId;
            if (warehouseLocations.Count >= 2)
            {
                dstWhId = warehouseLocations[1].WarehouseId;
                dstLocId = warehouseLocations[1].LocationId;
            }
            else
            {
                var tempWh = new Warehouse
                {
                    WarehouseName = $"TEST-C04-WH-{Guid.NewGuid():N}"[..24],
                    WarehouseType = WarehouseTypes.Platform,
                    Address = "Test C04 Address",
                    IsActive = true
                };
                context.Warehouses.Add(tempWh);
                await context.SaveChangesAsync();

                var tempLoc = new WarehouseLocation
                {
                    WarehouseId = tempWh.WarehouseId,
                    LocationCode = "C04-A1",
                    StorageType = "Standard",
                    IsSellable = true,
                    IsActive = true
                };
                context.WarehouseLocations.Add(tempLoc);
                await context.SaveChangesAsync();

                dstWhId = tempWh.WarehouseId;
                dstLocId = tempLoc.LocationId;
            }
            var variantId = await context.ProductVariants.AsNoTracking().Select(v => v.VariantId).FirstAsync();
            var sellerId = await context.Sellers.AsNoTracking().Select(s => s.SellerId).FirstAsync();

            var uow = new UnitOfWork(context);
            var actor = new MutableActor(creatorId, RoleNames.Admin, RoleNames.WarehouseManager);
            var ledger = new InventoryLedgerService(
                new InventoryRepository(context),
                uow,
                actor,
                new InventoryQueryValidator(),
                new StockMovementQueryValidator());

            // 1. StockCount SoD
            var countService = new StockCountService(
                new StockCountRepository(context),
                ledger,
                uow,
                actor,
                new CreateStockCountRequestValidator(),
                new RecordStockCountRequestValidator());

            var count = await countService.CreateAsync(new CreateStockCountRequestDto
            {
                WarehouseId = srcWhId,
                Note = "TEST-C04-COUNT",
                Items = [new CreateStockCountItemDto { LocationId = srcLocId, VariantId = variantId }]
            });
            await countService.RecordAsync(count.StockCountId, new RecordStockCountRequestDto
            {
                SubmitForApproval = true,
                Items =
                [
                    new RecordStockCountItemDto
                    {
                        StockCountDetailId = count.Details[0].StockCountDetailId,
                        CountedQuantity = count.Details[0].SystemQuantity
                    }
                ]
            });

            var countSelfEx = await Assert.ThrowsAsync<BusinessException>(() => countService.ApproveAsync(count.StockCountId));
            Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, countSelfEx.Code);
            Assert.Equal(409, countSelfEx.HttpStatus);

            actor.UserId = approverId;
            var approvedCount = await countService.ApproveAsync(count.StockCountId);
            Assert.Equal(StockCountStatuses.Approved, approvedCount.Status);

            // 2. StockTransfer SoD
            actor.UserId = creatorId;
            var transferService = new StockTransferService(
                new StockTransferRepository(context),
                ledger,
                uow,
                actor,
                new CreateStockTransferRequestValidator(),
                new ReceiveStockTransferRequestValidator());

            var transfer = await transferService.CreateAsync(new CreateStockTransferRequestDto
            {
                SourceWarehouseId = srcWhId,
                DestinationWarehouseId = dstWhId,
                Note = "TEST-C04-TRANSFER",
                Items =
                [
                    new CreateStockTransferItemDto
                    {
                        VariantId = variantId,
                        SourceLocationId = srcLocId,
                        DestinationLocationId = dstLocId,
                        Quantity = 1
                    }
                ]
            });

            var transferSelfEx = await Assert.ThrowsAsync<BusinessException>(() => transferService.ApproveAsync(transfer.TransferId));
            Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, transferSelfEx.Code);
            Assert.Equal(409, transferSelfEx.HttpStatus);

            actor.UserId = approverId;
            var approvedTransfer = await transferService.ApproveAsync(transfer.TransferId);
            Assert.Equal(StockTransferStatuses.Approved, approvedTransfer.Status);

            // 3. Settlement SoD
            var now = DateTime.UtcNow;
            var settlement = new SellerSettlement
            {
                SellerId = sellerId,
                SettlementCode = $"TEST-C04-{Guid.NewGuid():N}"[..24],
                PeriodStart = now.AddDays(-7),
                PeriodEnd = now,
                GrossAmount = 100_000m,
                RefundDeductionAmount = 0m,
                CommissionRateSnapshot = 10m,
                CommissionAmount = 10_000m,
                NetPayoutAmount = 90_000m,
                Status = SettlementStatuses.Pending,
                CreatedBy = creatorId,
                CreatedAt = now
            };
            context.SellerSettlements.Add(settlement);
            await context.SaveChangesAsync();

            actor.UserId = creatorId;
            var settlementService = new SettlementService(
                new SettlementRepository(context),
                uow,
                actor,
                new GenerateSettlementRequestValidator(),
                new MarkSettlementPaidRequestValidator(),
                new UpdateSellerCommissionRequestValidator());

            var settlementSelfEx = await Assert.ThrowsAsync<BusinessException>(() =>
                settlementService.ApproveSettlementAsync(settlement.SettlementId));
            Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, settlementSelfEx.Code);
            Assert.Equal(409, settlementSelfEx.HttpStatus);

            actor.UserId = approverId;
            var approvedSettlement = await settlementService.ApproveSettlementAsync(settlement.SettlementId);
            Assert.Equal(SettlementStatuses.Approved, approvedSettlement.Status);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
