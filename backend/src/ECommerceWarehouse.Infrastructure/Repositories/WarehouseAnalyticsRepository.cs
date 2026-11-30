using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public sealed class WarehouseAnalyticsRepository : IWarehouseAnalyticsRepository
{
    private readonly ApplicationDbContext _context;

    public WarehouseAnalyticsRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<VariantSalesStockSnapshot>> GetVariantSalesStockSnapshotsAsync(
        long? warehouseId = null,
        long? sellerId = null,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        var cutoff30 = nowUtc.AddDays(-30);
        var cutoff7 = nowUtc.AddDays(-7);

        // 1. Lấy tồn kho bán được (IsSellable = 1, IsActive = 1)
        var invQuery = _context.Inventories
            .AsNoTracking()
            .Where(i => i.Location.IsSellable && i.Location.IsActive);

        if (warehouseId.HasValue)
        {
            invQuery = invQuery.Where(i => i.WarehouseId == warehouseId.Value);
        }

        if (sellerId.HasValue)
        {
            invQuery = invQuery.Where(i => i.Variant.Product.Shop.SellerId == sellerId.Value);
        }

        var stockByVariant = await invQuery
            .GroupBy(i => i.VariantId)
            .Select(g => new
            {
                VariantId = g.Key,
                Available = g.Sum(x => x.QuantityOnHand - x.QuantityReserved)
            })
            .ToDictionaryAsync(x => x.VariantId, x => x.Available, cancellationToken);

        // 2. Lấy danh sách biến thể liên quan (đang có bản ghi tồn kho hoặc thuộc seller)
        var variantsQuery = _context.ProductVariants
            .AsNoTracking()
            .Where(v => v.IsActive);

        if (sellerId.HasValue)
        {
            variantsQuery = variantsQuery.Where(v => v.Product.Shop.SellerId == sellerId.Value);
        }
        else if (warehouseId.HasValue)
        {
            var variantIdsInWh = stockByVariant.Keys.ToList();
            variantsQuery = variantsQuery.Where(v => variantIdsInWh.Contains(v.VariantId));
        }

        var variants = await variantsQuery
            .OrderBy(v => v.VariantId)
            .Select(v => new
            {
                v.VariantId,
                v.SKU,
                v.Product.ProductName,
                v.VariantName,
                v.Product.Shop.ShopName,
                v.CreatedAt
            })
            .ToListAsync(cancellationToken);

        if (variants.Count == 0)
        {
            return Array.Empty<VariantSalesStockSnapshot>();
        }

        var variantIds = variants.Select(v => v.VariantId).ToList();

        // 3. Lấy lịch sử đơn bán hợp lệ (không bị Cancelled) trong 30 ngày gần nhất
        var orderLinesQuery = _context.OrderItems
            .AsNoTracking()
            .Where(oi =>
                variantIds.Contains(oi.VariantId) &&
                oi.SellerOrder.Status != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Expired" &&
                oi.SellerOrder.Order.CreatedAt >= cutoff30);

        if (warehouseId.HasValue)
        {
            orderLinesQuery = orderLinesQuery.Where(oi => oi.SellerOrder.WarehouseId == warehouseId.Value);
        }

        var orderLines = await orderLinesQuery
            .Select(oi => new
            {
                oi.VariantId,
                oi.Quantity,
                oi.SellerOrder.Order.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var salesByVariant = orderLines
            .GroupBy(x => x.VariantId)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    Sold7 = g.Where(x => x.CreatedAt >= cutoff7).Sum(x => x.Quantity),
                    Sold30 = g.Sum(x => x.Quantity),
                    DistinctDays = g.Select(x => x.CreatedAt.Date).Distinct().Count()
                });

        var result = new List<VariantSalesStockSnapshot>(variants.Count);
        foreach (var v in variants)
        {
            var available = Math.Max(0, stockByVariant.GetValueOrDefault(v.VariantId, 0));
            salesByVariant.TryGetValue(v.VariantId, out var sales);

            result.Add(new VariantSalesStockSnapshot(
                v.VariantId,
                v.SKU,
                v.ProductName,
                v.VariantName,
                v.ShopName,
                v.CreatedAt,
                available,
                sales?.Sold7 ?? 0,
                sales?.Sold30 ?? 0,
                sales?.DistinctDays ?? 0));
        }

        return result;
    }

    public async Task<IssuePickingSourceProjection?> GetIssueForPickingRouteAsync(
        long issueId,
        CancellationToken cancellationToken = default)
    {
        var issue = await _context.InventoryIssues
            .AsNoTracking()
            .Where(i => i.IssueId == issueId)
            .Select(i => new
            {
                i.IssueId,
                i.WarehouseId,
                Lines = i.Details
                    .OrderBy(d => d.IssueDetailId)
                    .Select(d => new IssuePickingLineSource(
                        d.IssueDetailId,
                        d.VariantId,
                        d.Variant.SKU,
                        d.Variant.Barcode ?? d.Variant.SKU,
                        d.Variant.Product.ProductName,
                        d.LocationId,
                        d.Location.LocationCode,
                        d.Location.StorageType,
                        d.Quantity,
                        d.PickedQuantity))
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        return issue is null
            ? null
            : new IssuePickingSourceProjection(issue.IssueId, issue.WarehouseId, issue.Lines);
    }
}
