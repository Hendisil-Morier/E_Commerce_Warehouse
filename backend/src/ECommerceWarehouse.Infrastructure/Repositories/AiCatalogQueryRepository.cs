using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

/// <summary>
/// Truy vấn đọc dữ liệu sản phẩm thật từ MySQL (chỉ ProductStatus.Active và Shop.IsActive)
/// kết hợp tồn khả dụng từ VariantAvailabilities phục vụ Chatbot và Related Products.
/// Dùng Select projection chỉ lấy đúng cột cần thiết (tối ưu hiệu năng và tránh phụ thuộc cột phụ).
/// </summary>
public sealed class AiCatalogQueryRepository : IAiCatalogQueryRepository
{
    private readonly ApplicationDbContext _context;

    public AiCatalogQueryRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<CatalogCandidateProjection>> SearchActiveProductsAsync(
        CatalogSearchCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Products
            .AsNoTracking()
            .Where(p => p.ProductStatus == ProductStatus.Active && p.Shop.IsActive);

        if (criteria.CategoryIds is { Count: > 0 })
        {
            query = query.Where(p => criteria.CategoryIds.Contains(p.CategoryId));
        }

        var cleanKeywords = criteria.Keywords
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        if (cleanKeywords.Count > 0 && !criteria.MatchAnyKeyword)
        {
            foreach (var kw in cleanKeywords)
            {
                var pattern = $"%{kw}%";
                query = query.Where(p =>
                    EF.Functions.Like(p.ProductName, pattern) ||
                    (p.Description != null && EF.Functions.Like(p.Description, pattern)) ||
                    EF.Functions.Like(p.Category.CategoryName, pattern));
            }
        }

        if (criteria.MinPrice.HasValue)
        {
            var min = criteria.MinPrice.Value;
            query = query.Where(p => p.Variants.Any(v => v.IsActive && v.Price >= min));
        }

        if (criteria.MaxPrice.HasValue)
        {
            var max = criteria.MaxPrice.Value;
            query = query.Where(p => p.Variants.Any(v => v.IsActive && v.Price <= max));
        }

        var baseRows = await SelectBaseProductRows(query.OrderByDescending(p => p.CreatedAt).Take(80))
            .ToListAsync(cancellationToken);

        if (cleanKeywords.Count > 0 && criteria.MatchAnyKeyword)
        {
            baseRows = baseRows
                .Where(p => cleanKeywords.Any(kw =>
                    p.ProductName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    (p.Description != null && p.Description.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                    p.CategoryName.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var projected = await EnrichWithImagesVariantsAndAvailabilityAsync(baseRows, cancellationToken);

        if (criteria.InStockOnly)
        {
            projected = projected.Where(p => p.InStock).ToList();
        }

        IEnumerable<CatalogCandidateProjection> ordered = criteria.SortBy?.ToLowerInvariant() switch
        {
            "price_asc" => projected.OrderBy(p => p.MinPrice ?? decimal.MaxValue),
            "price_desc" => projected.OrderByDescending(p => p.MinPrice ?? 0m),
            "newest" => projected.OrderByDescending(p => p.CreatedAt),
            _ => projected
                .OrderByDescending(p => p.InStock)
                .ThenByDescending(p => ScoreKeywordMatch(p, cleanKeywords))
                .ThenByDescending(p => p.CreatedAt)
        };

        return ordered.Take(Math.Clamp(criteria.Limit, 1, 20)).ToList();
    }

    public async Task<IReadOnlyList<CatalogCandidateProjection>> GetActiveProductsByIdsAsync(
        IReadOnlyCollection<long> productIds,
        CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0)
        {
            return Array.Empty<CatalogCandidateProjection>();
        }

        var baseRows = await SelectBaseProductRows(
            _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.ProductId) && p.ProductStatus == ProductStatus.Active && p.Shop.IsActive))
            .ToListAsync(cancellationToken);

        return await EnrichWithImagesVariantsAndAvailabilityAsync(baseRows, cancellationToken);
    }

    public async Task<CatalogProductAnchorProjection?> GetActiveProductAnchorAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        var anchor = await _context.Products
            .AsNoTracking()
            .Where(x => x.ProductId == productId && x.ProductStatus == ProductStatus.Active && x.Shop.IsActive)
            .Select(x => new
            {
                x.ProductId,
                x.ProductName,
                x.ShopId,
                x.CategoryId,
                x.Category.ParentCategoryId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (anchor is null) return null;

        var prices = await _context.ProductVariants
            .AsNoTracking()
            .Where(v => v.ProductId == productId && v.IsActive)
            .Select(v => v.Price)
            .ToListAsync(cancellationToken);

        return new CatalogProductAnchorProjection(
            anchor.ProductId,
            anchor.ProductName,
            anchor.ShopId,
            anchor.CategoryId,
            anchor.ParentCategoryId,
            prices.Count > 0 ? prices.Min() : null,
            prices.Count > 0 ? prices.Max() : null);
    }

    public async Task<CoOccurrenceStatsProjection> GetProductCoOccurrenceAsync(
        long productId,
        int lookbackDays = 180,
        int maxNeighbors = 25,
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(lookbackDays, 7, 365));

        var validOrderLines = _context.OrderItems
            .AsNoTracking()
            .Where(oi =>
                oi.SellerOrder.Status != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Expired" &&
                oi.SellerOrder.Order.CreatedAt >= cutoff)
            .Select(oi => new
            {
                oi.SellerOrder.OrderId,
                oi.Variant.ProductId
            })
            .Distinct();

        var anchorOrderIds = await validOrderLines
            .Where(x => x.ProductId == productId)
            .Select(x => x.OrderId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (anchorOrderIds.Count == 0)
        {
            return new CoOccurrenceStatsProjection(
                0,
                new Dictionary<long, int>(),
                new Dictionary<long, int>());
        }

        var coNeighbors = await validOrderLines
            .Where(x => anchorOrderIds.Contains(x.OrderId) && x.ProductId != productId)
            .GroupBy(x => x.ProductId)
            .Select(g => new { ProductId = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(maxNeighbors)
            .ToListAsync(cancellationToken);

        var neighborIds = coNeighbors.Select(x => x.ProductId).ToList();
        var totalCounts = neighborIds.Count > 0
            ? await validOrderLines
                .Where(x => neighborIds.Contains(x.ProductId))
                .GroupBy(x => x.ProductId)
                .Select(g => new { ProductId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.ProductId, x => x.Count, cancellationToken)
            : new Dictionary<long, int>();

        return new CoOccurrenceStatsProjection(
            anchorOrderIds.Count,
            coNeighbors.ToDictionary(x => x.ProductId, x => x.Count),
            totalCounts);
    }

    public async Task<IReadOnlyList<CatalogCandidateProjection>> GetContentRelatedCandidatesAsync(
        long excludeProductId,
        long categoryId,
        long? parentCategoryId,
        long shopId,
        int maxCandidates = 60,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Products
            .AsNoTracking()
            .Where(p =>
                p.ProductId != excludeProductId &&
                p.ProductStatus == ProductStatus.Active &&
                p.Shop.IsActive &&
                (p.CategoryId == categoryId ||
                 p.ShopId == shopId ||
                 (parentCategoryId.HasValue && p.Category.ParentCategoryId == parentCategoryId.Value)))
            .OrderByDescending(p => p.CategoryId == categoryId)
            .ThenByDescending(p => p.CreatedAt)
            .Take(maxCandidates);

        var baseRows = await SelectBaseProductRows(query).ToListAsync(cancellationToken);
        return await EnrichWithImagesVariantsAndAvailabilityAsync(baseRows, cancellationToken);
    }

    private static IQueryable<BaseProductRow> SelectBaseProductRows(IQueryable<Domain.Entities.Catalog.Product> query)
    {
        return query.Select(p => new BaseProductRow(
            p.ProductId,
            p.ProductName,
            p.Description,
            p.ShopId,
            p.Shop.ShopName,
            p.CategoryId,
            p.Category.ParentCategoryId,
            p.Category.CategoryName,
            p.CreatedAt));
    }

    private async Task<List<CatalogCandidateProjection>> EnrichWithImagesVariantsAndAvailabilityAsync(
        IReadOnlyList<BaseProductRow> products,
        CancellationToken cancellationToken)
    {
        if (products.Count == 0)
        {
            return new List<CatalogCandidateProjection>();
        }

        var productIds = products.Select(p => p.ProductId).Distinct().ToList();

        var variants = await _context.ProductVariants
            .AsNoTracking()
            .Where(v => productIds.Contains(v.ProductId) && v.IsActive)
            .Select(v => new { v.VariantId, v.ProductId, v.Price })
            .ToListAsync(cancellationToken);

        var images = await _context.ProductImages
            .AsNoTracking()
            .Where(i => productIds.Contains(i.ProductId))
            .Select(i => new { i.ProductId, i.ImageUrl, i.IsPrimary, i.DisplayOrder })
            .ToListAsync(cancellationToken);

        var variantIds = variants.Select(v => v.VariantId).Distinct().ToList();
        var availabilityByVariant = new Dictionary<long, int>();

        if (variantIds.Count > 0)
        {
            var rows = await _context.VariantAvailabilities
                .AsNoTracking()
                .Where(v => variantIds.Contains(v.VariantId))
                .GroupBy(v => v.VariantId)
                .Select(g => new { VariantId = g.Key, Available = g.Sum(x => x.Available) })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                availabilityByVariant[row.VariantId] = (int)Math.Clamp(row.Available, 0m, int.MaxValue);
            }
        }

        var variantsByProduct = variants
            .GroupBy(v => v.ProductId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var primaryImageByProduct = images
            .GroupBy(i => i.ProductId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.DisplayOrder).Select(i => i.ImageUrl).FirstOrDefault());

        var result = new List<CatalogCandidateProjection>(products.Count);
        foreach (var p in products)
        {
            var pVariants = variantsByProduct.GetValueOrDefault(p.ProductId);
            var minPrice = pVariants is { Count: > 0 } ? pVariants.Min(v => v.Price) : (decimal?)null;
            var maxPrice = pVariants is { Count: > 0 } ? pVariants.Max(v => v.Price) : (decimal?)null;
            var totalAvailable = pVariants is { Count: > 0 }
                ? pVariants.Sum(v => availabilityByVariant.GetValueOrDefault(v.VariantId, 0))
                : 0;

            result.Add(new CatalogCandidateProjection(
                p.ProductId,
                p.ProductName,
                p.Description,
                p.ShopId,
                p.ShopName,
                p.CategoryId,
                p.ParentCategoryId,
                p.CategoryName,
                primaryImageByProduct.GetValueOrDefault(p.ProductId),
                minPrice,
                maxPrice,
                totalAvailable,
                p.CreatedAt));
        }

        return result;
    }

    private static int ScoreKeywordMatch(CatalogCandidateProjection product, IReadOnlyList<string> keywords)
    {
        if (keywords.Count == 0) return 0;
        var score = 0;
        foreach (var kw in keywords)
        {
            if (product.ProductName.Contains(kw, StringComparison.OrdinalIgnoreCase)) score += 3;
            else if (product.CategoryName.Contains(kw, StringComparison.OrdinalIgnoreCase)) score += 2;
            else if (product.Description?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) score += 1;
        }
        return score;
    }

    private sealed record BaseProductRow(
        long ProductId,
        string ProductName,
        string? Description,
        long ShopId,
        string ShopName,
        long CategoryId,
        long? ParentCategoryId,
        string CategoryName,
        DateTime CreatedAt);
}
