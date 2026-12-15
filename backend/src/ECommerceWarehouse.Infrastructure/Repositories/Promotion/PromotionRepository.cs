using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Promotion;
using ECommerceWarehouse.Domain.Entities.Promotion;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class PromotionRepository : IPromotionRepository
{
    private readonly ApplicationDbContext _context;

    public PromotionRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<List<VoucherDto>> GetAvailableVouchersAsync(long? shopId, string? scope, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var q = _context.Vouchers
            .AsNoTracking()
            .Where(v => v.IsActive && v.StartTime <= utcNow && v.EndTime >= utcNow && v.UsedCount < v.UsageLimit);

        if (shopId.HasValue && shopId.Value > 0)
        {
            q = q.Where(v => v.Scope == "Platform" || v.ShopId == shopId.Value);
        }

        if (!string.IsNullOrWhiteSpace(scope))
        {
            q = q.Where(v => v.Scope == scope);
        }

        return await q
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => new VoucherDto
            {
                VoucherId = v.VoucherId,
                Code = v.Code,
                Title = v.Title,
                Scope = v.Scope,
                ShopId = v.ShopId,
                ShopName = v.Shop != null ? v.Shop.ShopName : null,
                DiscountType = v.DiscountType,
                DiscountValue = v.DiscountValue,
                MaxDiscountAmount = v.MaxDiscountAmount,
                MinOrderAmount = v.MinOrderAmount,
                UsageLimit = v.UsageLimit,
                UsedCount = v.UsedCount,
                PerUserLimit = v.PerUserLimit,
                StartTime = v.StartTime,
                EndTime = v.EndTime,
                IsActive = v.IsActive,
                CreatedAt = v.CreatedAt
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<VoucherDto>> GetAllVouchersAsync(string? scope, long? shopId, CancellationToken cancellationToken = default)
    {
        var q = _context.Vouchers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(scope)) q = q.Where(v => v.Scope == scope);
        if (shopId.HasValue && shopId.Value > 0) q = q.Where(v => v.ShopId == shopId.Value);

        return await q
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => new VoucherDto
            {
                VoucherId = v.VoucherId,
                Code = v.Code,
                Title = v.Title,
                Scope = v.Scope,
                ShopId = v.ShopId,
                ShopName = v.Shop != null ? v.Shop.ShopName : null,
                DiscountType = v.DiscountType,
                DiscountValue = v.DiscountValue,
                MaxDiscountAmount = v.MaxDiscountAmount,
                MinOrderAmount = v.MinOrderAmount,
                UsageLimit = v.UsageLimit,
                UsedCount = v.UsedCount,
                PerUserLimit = v.PerUserLimit,
                StartTime = v.StartTime,
                EndTime = v.EndTime,
                IsActive = v.IsActive,
                CreatedAt = v.CreatedAt
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<VoucherDto>> GetSellerVouchersAsync(long sellerId, CancellationToken cancellationToken = default)
        => await _context.Vouchers
            .AsNoTracking()
            .Where(v => v.Scope == "Shop" && v.Shop != null && v.Shop.SellerId == sellerId)
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => new VoucherDto
            {
                VoucherId = v.VoucherId,
                Code = v.Code,
                Title = v.Title,
                Scope = v.Scope,
                ShopId = v.ShopId,
                ShopName = v.Shop != null ? v.Shop.ShopName : null,
                DiscountType = v.DiscountType,
                DiscountValue = v.DiscountValue,
                MaxDiscountAmount = v.MaxDiscountAmount,
                MinOrderAmount = v.MinOrderAmount,
                UsageLimit = v.UsageLimit,
                UsedCount = v.UsedCount,
                PerUserLimit = v.PerUserLimit,
                StartTime = v.StartTime,
                EndTime = v.EndTime,
                IsActive = v.IsActive,
                CreatedAt = v.CreatedAt
            })
            .ToListAsync(cancellationToken);

    public Task<Voucher?> GetVoucherByCodeAsync(string code, CancellationToken cancellationToken = default)
        => _context.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.Code == code, cancellationToken);

    public Task<Voucher?> GetVoucherByIdAsync(long voucherId, CancellationToken cancellationToken = default)
        => _context.Vouchers.Include(v => v.Shop).FirstOrDefaultAsync(v => v.VoucherId == voucherId, cancellationToken);

    public Task<bool> VoucherCodeExistsAsync(string code, CancellationToken cancellationToken = default)
        => _context.Vouchers.AsNoTracking().AnyAsync(v => v.Code == code, cancellationToken);

    public Task<int> CountCustomerVoucherUsagesAsync(long voucherId, long customerId, CancellationToken cancellationToken = default)
        => _context.VoucherUsages.AsNoTracking().CountAsync(u => u.VoucherId == voucherId && u.CustomerId == customerId, cancellationToken);

    public async Task AddVoucherAsync(Voucher voucher, CancellationToken cancellationToken = default)
        => await _context.Vouchers.AddAsync(voucher, cancellationToken);

    public async Task AddVoucherUsageAsync(VoucherUsage usage, CancellationToken cancellationToken = default)
        => await _context.VoucherUsages.AddAsync(usage, cancellationToken);

    public async Task<bool> TryConsumeVoucherAtomicAsync(long voucherId, CancellationToken cancellationToken = default)
    {
        var affected = await _context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Vouchers SET UsedCount = UsedCount + 1 WHERE VoucherId = {voucherId} AND IsActive = 1 AND UsedCount < UsageLimit AND StartTime <= UTC_TIMESTAMP(3) AND EndTime >= UTC_TIMESTAMP(3)",
            cancellationToken);
        return affected == 1;
    }

    public Task<bool> ShopBelongsToSellerAsync(long shopId, long sellerId, CancellationToken cancellationToken = default)
        => _context.Shops.AsNoTracking().AnyAsync(s => s.ShopId == shopId && s.SellerId == sellerId, cancellationToken);

    public Task<List<FlashSaleDto>> GetPublicFlashSalesAsync(DateTime utcNow, CancellationToken cancellationToken = default)
        => QueryFlashSalesAsync(onlyPublic: true, utcNow, cancellationToken);

    public Task<List<FlashSaleDto>> GetAllFlashSalesAsync(DateTime utcNow, CancellationToken cancellationToken = default)
        => QueryFlashSalesAsync(onlyPublic: false, utcNow, cancellationToken);

    private async Task<List<FlashSaleDto>> QueryFlashSalesAsync(bool onlyPublic, DateTime utcNow, CancellationToken cancellationToken)
    {
        var q = _context.FlashSales
            .AsNoTracking()
            .Include(f => f.Items)
                .ThenInclude(i => i.Variant)
                    .ThenInclude(v => v.Product)
                        .ThenInclude(p => p.Images)
            .AsQueryable();

        if (onlyPublic)
        {
            q = q.Where(f => f.IsActive && f.EndTime >= utcNow);
        }

        var list = await q
            .OrderByDescending(f => f.StartTime <= utcNow && f.EndTime >= utcNow)
            .ThenBy(f => f.StartTime)
            .Take(20)
            .ToListAsync(cancellationToken);

        return list.Select(f => new FlashSaleDto
        {
            FlashSaleId = f.FlashSaleId,
            Title = f.Title,
            Description = f.Description,
            StartTime = f.StartTime,
            EndTime = f.EndTime,
            IsActive = f.IsActive,
            LiveStatus = utcNow < f.StartTime ? "Upcoming" : (utcNow <= f.EndTime ? "Live" : "Ended"),
            Items = f.Items.Select(i =>
            {
                var primaryImg = i.Variant.Product.Images
                    .OrderByDescending(img => img.IsPrimary)
                    .ThenBy(img => img.DisplayOrder)
                    .FirstOrDefault()?.ImageUrl;

                return new FlashSaleItemDto
                {
                    FlashSaleItemId = i.FlashSaleItemId,
                    FlashSaleId = i.FlashSaleId,
                    VariantId = i.VariantId,
                    ProductId = i.Variant.ProductId,
                    ProductName = i.Variant.Product.ProductName,
                    VariantName = i.Variant.VariantName,
                    SKU = i.Variant.SKU,
                    ThumbnailUrl = primaryImg,
                    OriginalPrice = i.Variant.Price,
                    SalePrice = i.SalePrice,
                    QuantityLimit = i.QuantityLimit,
                    SoldQuantity = i.SoldQuantity,
                    MaxPerCustomer = i.MaxPerCustomer
                };
            }).ToList()
        }).ToList();
    }

    public Task<FlashSale?> GetFlashSaleByIdAsync(long flashSaleId, CancellationToken cancellationToken = default)
        => _context.FlashSales.FirstOrDefaultAsync(f => f.FlashSaleId == flashSaleId, cancellationToken);

    public async Task AddFlashSaleAsync(FlashSale flashSale, CancellationToken cancellationToken = default)
        => await _context.FlashSales.AddAsync(flashSale, cancellationToken);

    public async Task<Dictionary<long, ActiveFlashSaleDeal>> GetActiveFlashSaleDealsAsync(
        IReadOnlyCollection<long> variantIds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (variantIds.Count == 0) return new();

        var deals = await _context.FlashSaleItems
            .AsNoTracking()
            .Where(i =>
                variantIds.Contains(i.VariantId) &&
                i.FlashSale.IsActive &&
                i.FlashSale.StartTime <= utcNow &&
                i.FlashSale.EndTime >= utcNow &&
                i.SoldQuantity < i.QuantityLimit)
            .OrderBy(i => i.SalePrice)
            .Select(i => new ActiveFlashSaleDeal
            {
                FlashSaleItemId = i.FlashSaleItemId,
                FlashSaleId = i.FlashSaleId,
                VariantId = i.VariantId,
                SalePrice = i.SalePrice,
                QuantityLimit = i.QuantityLimit,
                SoldQuantity = i.SoldQuantity,
                MaxPerCustomer = i.MaxPerCustomer
            })
            .ToListAsync(cancellationToken);

        return deals
            .GroupBy(d => d.VariantId)
            .ToDictionary(g => g.Key, g => g.First());
    }

    public async Task<bool> TryConsumeFlashSaleItemAtomicAsync(long flashSaleItemId, int quantity, CancellationToken cancellationToken = default)
    {
        var affected = await _context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE FlashSaleItems SET SoldQuantity = SoldQuantity + {quantity} WHERE FlashSaleItemId = {flashSaleItemId} AND SoldQuantity + {quantity} <= QuantityLimit",
            cancellationToken);
        return affected == 1;
    }

    public Task<List<VoucherUsage>> GetVoucherUsagesByOrderIdAsync(long orderId, CancellationToken cancellationToken = default)
        => _context.VoucherUsages
            .Where(u => u.OrderId == orderId)
            .ToListAsync(cancellationToken);

    public void RemoveVoucherUsages(IEnumerable<VoucherUsage> usages)
        => _context.VoucherUsages.RemoveRange(usages);

    public Task ReleaseVoucherAtomicAsync(long voucherId, CancellationToken cancellationToken = default)
        => _context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Vouchers SET UsedCount = GREATEST(0, UsedCount - 1) WHERE VoucherId = {voucherId}",
            cancellationToken);

    public async Task ReleaseFlashSaleItemsForOrderItemsAsync(
        DateTime orderCreatedAtUtc,
        IReadOnlyList<(long VariantId, decimal UnitPrice, int Quantity)> items,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0) return;

        var variantIds = items.Select(i => i.VariantId).Distinct().ToList();
        var candidateDeals = await _context.FlashSaleItems
            .AsNoTracking()
            .Where(i =>
                variantIds.Contains(i.VariantId) &&
                i.SoldQuantity > 0 &&
                i.FlashSale.StartTime <= orderCreatedAtUtc &&
                i.FlashSale.EndTime >= orderCreatedAtUtc)
            .OrderBy(i => i.SalePrice)
            .Select(i => new { i.FlashSaleItemId, i.VariantId, i.SalePrice })
            .ToListAsync(cancellationToken);

        if (candidateDeals.Count == 0) return;

        foreach (var item in items)
        {
            if (item.Quantity <= 0) continue;
            var match = candidateDeals.FirstOrDefault(d =>
                d.VariantId == item.VariantId && d.SalePrice == item.UnitPrice);
            if (match == null) continue;

            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE FlashSaleItems SET SoldQuantity = GREATEST(0, SoldQuantity - {item.Quantity}) WHERE FlashSaleItemId = {match.FlashSaleItemId}",
                cancellationToken);
        }
    }
}
