using System.Data.Common;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ECommerceWarehouse.Infrastructure.Repositories;

/// <summary>
/// Repository tối ưu (không N+1, batch enrich) cho toàn bộ hệ thống AI cá nhân hóa & Customer Intelligence.
/// Luôn lọc bỏ đơn hàng bị hủy, hết hạn, trả hàng hoặc đã hoàn tiền thành công.
/// Có fallback an toàn nếu bảng UserBehaviorEvents chưa được chạy migration trên môi trường local.
/// </summary>
public sealed class PersonalizationRepository : IPersonalizationRepository
{
    private readonly ApplicationDbContext _context;
    private readonly ILogger<PersonalizationRepository> _logger;

    public PersonalizationRepository(
        ApplicationDbContext context,
        ILogger<PersonalizationRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<UserSignalsSnapshot> GetUserSignalsAsync(
        long userId,
        int lookbackDays = 180,
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(lookbackDays, 7, 365));

        // 1. Lịch sử mua hàng hợp lệ (loại trừ đơn Cancelled/Expired, SellerOrder Cancelled/Returned và đơn đã hoàn tiền)
        var refundedOrderIds = await _context.Refunds
            .AsNoTracking()
            .Where(r =>
                r.Payment.Order.CustomerId == userId &&
                (r.RefundStatus == "Completed" || r.RefundStatus == "Approved"))
            .Select(r => r.Payment.OrderId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var purchases = await _context.OrderItems
            .AsNoTracking()
            .Where(oi =>
                oi.SellerOrder.Order.CustomerId == userId &&
                oi.SellerOrder.Order.CreatedAt >= cutoff &&
                oi.SellerOrder.Order.OrderStatus != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Expired" &&
                oi.SellerOrder.Status != "Cancelled" &&
                oi.SellerOrder.Status != "Returned" &&
                !refundedOrderIds.Contains(oi.SellerOrder.OrderId))
            .OrderByDescending(oi => oi.SellerOrder.Order.CreatedAt)
            .Take(100)
            .Select(oi => new UserPurchaseSignalRow(
                oi.SellerOrder.OrderId,
                oi.Variant.ProductId,
                oi.Variant.Product.ProductName,
                oi.Variant.Product.Description,
                oi.Variant.VariantName,
                oi.Variant.Product.CategoryId,
                oi.Variant.Product.Category.ParentCategoryId,
                oi.Variant.Product.Category.CategoryName,
                oi.Variant.Product.ShopId,
                oi.Variant.Product.Shop.ShopName,
                oi.UnitPrice,
                oi.Quantity,
                oi.SellerOrder.Order.CreatedAt))
            .ToListAsync(cancellationToken);

        // 2. Giỏ hàng hiện tại (tín hiệu riêng nóng nhất)
        var cartItems = await _context.CartItems
            .AsNoTracking()
            .Where(ci =>
                ci.Cart.UserId == userId &&
                ci.Variant.IsActive &&
                ci.Variant.Product.ProductStatus == ProductStatus.Active &&
                ci.Variant.Product.Shop.IsActive)
            .OrderByDescending(ci => ci.AddedAt)
            .Take(40)
            .Select(ci => new UserCartSignalRow(
                ci.Variant.ProductId,
                ci.VariantId,
                ci.Variant.Product.ProductName,
                ci.Variant.Product.Description,
                ci.Variant.VariantName,
                ci.Variant.Product.CategoryId,
                ci.Variant.Product.Category.ParentCategoryId,
                ci.Variant.Product.Category.CategoryName,
                ci.Variant.Product.ShopId,
                ci.Variant.Product.Shop.ShopName,
                ci.Variant.Price,
                ci.Quantity,
                ci.AddedAt))
            .ToListAsync(cancellationToken);

        // 3. Wishlist hiện tại
        var wishlistRaw = await _context.WishlistItems
            .AsNoTracking()
            .Where(wi =>
                wi.Wishlist.UserId == userId &&
                wi.Product.ProductStatus == ProductStatus.Active &&
                wi.Product.Shop.IsActive)
            .OrderByDescending(wi => wi.AddedAt)
            .Take(50)
            .Select(wi => new
            {
                wi.ProductId,
                wi.Product.ProductName,
                wi.Product.Description,
                wi.Product.CategoryId,
                wi.Product.Category.ParentCategoryId,
                wi.Product.Category.CategoryName,
                wi.Product.ShopId,
                wi.Product.Shop.ShopName,
                MinPrice = wi.Product.Variants.Where(v => v.IsActive).Select(v => (decimal?)v.Price).Min(),
                wi.AddedAt
            })
            .ToListAsync(cancellationToken);

        var wishlistItems = wishlistRaw
            .Select(w => new UserWishlistSignalRow(
                w.ProductId,
                w.ProductName,
                w.Description,
                w.CategoryId,
                w.ParentCategoryId,
                w.CategoryName,
                w.ShopId,
                w.ShopName,
                w.MinPrice,
                w.AddedAt))
            .ToList();

        // 4. Reviews của chính khách hàng này (xác minh chính xác ProductId & ShopId từ OrderItem)
        var reviews = await _context.Reviews
            .AsNoTracking()
            .Where(r => r.CustomerId == userId && r.CreatedAt >= cutoff)
            .OrderByDescending(r => r.CreatedAt)
            .Take(60)
            .Select(r => new UserReviewSignalRow(
                r.OrderItem.Variant.ProductId,
                r.OrderItem.Variant.Product.ShopId,
                r.OrderItem.Variant.Product.CategoryId,
                r.OrderItem.Variant.Product.Category.ParentCategoryId,
                r.OrderItem.Variant.Product.ProductName,
                r.Rating,
                r.CreatedAt))
            .ToListAsync(cancellationToken);

        // 5. UserBehaviorEvents (fallback an toàn nếu bảng chưa migration)
        var behaviorEvents = await ExecuteBehaviorQuerySafeAsync(
            async ct => await _context.UserBehaviorEvents
                .AsNoTracking()
                .Where(e => e.UserId == userId && e.CreatedAt >= DateTime.UtcNow.AddDays(-60))
                .OrderByDescending(e => e.CreatedAt)
                .Take(150)
                .Select(e => new UserBehaviorSignalRow(
                    e.EventId,
                    e.EventType,
                    e.ProductId,
                    e.CategoryId,
                    e.SearchQuery,
                    e.RecommendationSource,
                    e.CreatedAt))
                .ToListAsync(ct),
            new List<UserBehaviorSignalRow>(),
            cancellationToken);

        return new UserSignalsSnapshot(
            purchases,
            cartItems,
            wishlistItems,
            reviews,
            behaviorEvents);
    }

    public async Task<IReadOnlyList<UserBehaviorSignalRow>> GetSessionBehaviorEventsAsync(
        string sessionId,
        int lookbackDays = 30,
        int maxEvents = 120,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Array.Empty<UserBehaviorSignalRow>();
        }

        var cleanSession = sessionId.Trim();
        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(lookbackDays, 1, 90));

        return await ExecuteBehaviorQuerySafeAsync(
            async ct => await _context.UserBehaviorEvents
                .AsNoTracking()
                .Where(e => e.SessionId == cleanSession && e.UserId == null && e.CreatedAt >= cutoff)
                .OrderByDescending(e => e.CreatedAt)
                .Take(Math.Clamp(maxEvents, 1, 200))
                .Select(e => new UserBehaviorSignalRow(
                    e.EventId,
                    e.EventType,
                    e.ProductId,
                    e.CategoryId,
                    e.SearchQuery,
                    e.RecommendationSource,
                    e.CreatedAt))
                .ToListAsync(ct),
            new List<UserBehaviorSignalRow>(),
            cancellationToken);
    }

    public async Task<IReadOnlyList<EnrichedCatalogCandidate>> GetActiveCatalogCandidatesAsync(
        IReadOnlyCollection<long>? categoryIds = null,
        IReadOnlyCollection<long>? shopIds = null,
        IReadOnlyCollection<long>? productIds = null,
        bool includeGeneralPool = false,
        int maxCandidates = 160,
        CancellationToken cancellationToken = default)
    {
        var safeMax = Math.Clamp(maxCandidates, 1, 300);
        var baseQuery = _context.Products
            .AsNoTracking()
            .Where(p => p.ProductStatus == ProductStatus.Active && p.Shop.IsActive);

        var collected = new Dictionary<long, BaseCatalogRow>();

        if (productIds is { Count: > 0 })
        {
            var idList = productIds.Distinct().Take(safeMax).ToList();
            var rows = await SelectBaseRows(baseQuery.Where(p => idList.Contains(p.ProductId)))
                .ToListAsync(cancellationToken);
            foreach (var r in rows) collected[r.ProductId] = r;
        }
        else
        {
            var hasCat = categoryIds is { Count: > 0 };
            var hasShop = shopIds is { Count: > 0 };

            if (hasCat || hasShop)
            {
                var catList = hasCat ? categoryIds!.Distinct().ToList() : new List<long>();
                var shopList = hasShop ? shopIds!.Distinct().ToList() : new List<long>();

                var targeted = await SelectBaseRows(
                        baseQuery
                            .Where(p =>
                                (hasCat && (catList.Contains(p.CategoryId) || (p.Category.ParentCategoryId.HasValue && catList.Contains(p.Category.ParentCategoryId.Value)))) ||
                                (hasShop && shopList.Contains(p.ShopId)))
                            .OrderByDescending(p => p.CreatedAt)
                            .Take(safeMax))
                    .ToListAsync(cancellationToken);

                foreach (var r in targeted) collected[r.ProductId] = r;
            }

            if (includeGeneralPool && collected.Count < safeMax)
            {
                var remaining = safeMax - collected.Count;
                var generalRows = await SelectBaseRows(
                        baseQuery
                            .OrderByDescending(p => p.CreatedAt)
                            .Take(remaining + 30))
                    .ToListAsync(cancellationToken);

                foreach (var r in generalRows)
                {
                    if (collected.Count >= safeMax) break;
                    collected.TryAdd(r.ProductId, r);
                }
            }
        }

        if (collected.Count == 0)
        {
            return Array.Empty<EnrichedCatalogCandidate>();
        }

        return await BatchEnrichCandidatesAsync(collected.Values.ToList(), cancellationToken);
    }

    public async Task<IReadOnlyList<EnrichedCatalogCandidate>> GetPopularActiveProductsAsync(
        int limit = 24,
        int lookbackDays = 60,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 60);
        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(lookbackDays, 7, 365));

        var topSoldIds = await _context.OrderItems
            .AsNoTracking()
            .Where(oi =>
                oi.SellerOrder.Order.CreatedAt >= cutoff &&
                oi.SellerOrder.Order.OrderStatus != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Expired" &&
                oi.SellerOrder.Status != "Cancelled" &&
                oi.SellerOrder.Status != "Returned" &&
                oi.Variant.Product.ProductStatus == ProductStatus.Active &&
                oi.Variant.Product.Shop.IsActive)
            .GroupBy(oi => oi.Variant.ProductId)
            .Select(g => new { ProductId = g.Key, Orders = g.Count() })
            .OrderByDescending(x => x.Orders)
            .Take(safeLimit)
            .Select(x => x.ProductId)
            .ToListAsync(cancellationToken);

        var collected = new Dictionary<long, BaseCatalogRow>();

        if (topSoldIds.Count > 0)
        {
            var soldRows = await SelectBaseRows(
                    _context.Products
                        .AsNoTracking()
                        .Where(p => topSoldIds.Contains(p.ProductId) && p.ProductStatus == ProductStatus.Active && p.Shop.IsActive))
                .ToListAsync(cancellationToken);

            foreach (var r in soldRows) collected[r.ProductId] = r;
        }

        if (collected.Count < safeLimit)
        {
            var latestRows = await SelectBaseRows(
                    _context.Products
                        .AsNoTracking()
                        .Where(p => p.ProductStatus == ProductStatus.Active && p.Shop.IsActive)
                        .OrderByDescending(p => p.CreatedAt)
                        .Take(safeLimit * 2))
                .ToListAsync(cancellationToken);

            foreach (var r in latestRows)
            {
                if (collected.Count >= safeLimit) break;
                collected.TryAdd(r.ProductId, r);
            }
        }

        if (collected.Count == 0)
        {
            return Array.Empty<EnrichedCatalogCandidate>();
        }

        return await BatchEnrichCandidatesAsync(collected.Values.ToList(), cancellationToken);
    }

    public async Task<MultiAnchorCoOccurrenceResult> GetMultiAnchorCoOccurrenceAsync(
        IReadOnlyCollection<long> anchorProductIds,
        int lookbackDays = 180,
        int maxNeighbors = 40,
        CancellationToken cancellationToken = default)
    {
        var anchors = anchorProductIds.Where(id => id > 0).Distinct().Take(20).ToList();
        if (anchors.Count == 0)
        {
            return new MultiAnchorCoOccurrenceResult(0, new Dictionary<long, AssociationPairStats>());
        }

        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(lookbackDays, 7, 365));

        var baseQuery = _context.OrderItems
            .AsNoTracking()
            .Where(oi =>
                oi.SellerOrder.Order.CreatedAt >= cutoff &&
                oi.SellerOrder.Order.OrderStatus != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Expired" &&
                oi.SellerOrder.Status != "Cancelled" &&
                oi.SellerOrder.Status != "Returned");

        // Lọc trước danh sách OrderId có chứa ít nhất 1 anchor product ngay trên SQL để tránh tải toàn bộ 180 ngày OrderItems vào RAM
        var anchorOrderIds = await baseQuery
            .Where(oi => anchors.Contains(oi.Variant.ProductId))
            .Select(oi => oi.SellerOrder.OrderId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (anchorOrderIds.Count == 0)
        {
            return new MultiAnchorCoOccurrenceResult(0, new Dictionary<long, AssociationPairStats>());
        }

        var totalOrders = await baseQuery
            .Select(oi => oi.SellerOrder.OrderId)
            .Distinct()
            .CountAsync(cancellationToken);

        // DISTINCT (OrderId, ProductId) chỉ trong các đơn có chứa anchor product
        var anchorOrderProducts = await baseQuery
            .Where(oi => anchorOrderIds.Contains(oi.SellerOrder.OrderId))
            .Select(oi => new { oi.SellerOrder.OrderId, oi.Variant.ProductId })
            .Distinct()
            .ToListAsync(cancellationToken);

        if (anchorOrderProducts.Count == 0)
        {
            return new MultiAnchorCoOccurrenceResult(totalOrders, new Dictionary<long, AssociationPairStats>());
        }

        var ordersByAnchor = new Dictionary<long, HashSet<long>>();
        var productsByOrder = new Dictionary<long, List<long>>();
        var anchorSet = anchors.ToHashSet();
        var candidateIdSet = new HashSet<long>();

        foreach (var row in anchorOrderProducts)
        {
            if (anchorSet.Contains(row.ProductId))
            {
                if (!ordersByAnchor.TryGetValue(row.ProductId, out var orderSet))
                {
                    orderSet = new HashSet<long>();
                    ordersByAnchor[row.ProductId] = orderSet;
                }
                orderSet.Add(row.OrderId);
            }
            else
            {
                candidateIdSet.Add(row.ProductId);
            }

            if (!productsByOrder.TryGetValue(row.OrderId, out var prodList))
            {
                prodList = new List<long>();
                productsByOrder[row.OrderId] = prodList;
            }
            prodList.Add(row.ProductId);
        }

        var candidateOrderCounts = candidateIdSet.Count > 0
            ? await baseQuery
                .Where(oi => candidateIdSet.Contains(oi.Variant.ProductId))
                .GroupBy(oi => oi.Variant.ProductId)
                .Select(g => new { ProductId = g.Key, OrderCount = g.Select(x => x.SellerOrder.OrderId).Distinct().Count() })
                .ToDictionaryAsync(x => x.ProductId, x => x.OrderCount, cancellationToken)
            : new Dictionary<long, int>();

        var bestPairByCandidate = new Dictionary<long, AssociationPairStats>();

        foreach (var anchorId in anchors)
        {
            if (!ordersByAnchor.TryGetValue(anchorId, out var anchorOrders) || anchorOrders.Count == 0)
            {
                continue;
            }

            var coCounts = new Dictionary<long, int>();
            foreach (var orderId in anchorOrders)
            {
                foreach (var otherProdId in productsByOrder[orderId])
                {
                    if (otherProdId == anchorId || anchorSet.Contains(otherProdId)) continue;
                    coCounts[otherProdId] = coCounts.GetValueOrDefault(otherProdId, 0) + 1;
                }
            }

            var anchorOrderCount = anchorOrders.Count;
            foreach (var (candidateId, coCount) in coCounts)
            {
                var candOrderCount = candidateOrderCounts.TryGetValue(candidateId, out var count)
                    ? Math.Max(coCount, count)
                    : coCount;

                var support = totalOrders > 0 ? (double)coCount / totalOrders : 0.0;
                var confidence = (double)coCount / anchorOrderCount;
                var expectedCandProb = totalOrders > 0 ? (double)candOrderCount / totalOrders : 0.0;
                var lift = expectedCandProb > 0 ? confidence / expectedCandProb : 1.0;
                var ochiai = coCount / Math.Sqrt((double)anchorOrderCount * candOrderCount);

                var stats = new AssociationPairStats(
                    ProductId: candidateId,
                    AnchorProductId: anchorId,
                    CoOrderCount: coCount,
                    AnchorOrderCount: anchorOrderCount,
                    CandidateOrderCount: candOrderCount,
                    Support: support,
                    Confidence: Math.Clamp(confidence, 0.0, 1.0),
                    Lift: Math.Max(0.0, lift),
                    OchiaiScore: Math.Clamp(ochiai, 0.0, 1.0));

                if (!bestPairByCandidate.TryGetValue(candidateId, out var existing) ||
                    (stats.Confidence * 0.5 + stats.OchiaiScore * 0.5) > (existing.Confidence * 0.5 + existing.OchiaiScore * 0.5))
                {
                    bestPairByCandidate[candidateId] = stats;
                }
            }
        }

        var topNeighbors = bestPairByCandidate.Values
            .OrderByDescending(x => x.Confidence * 0.5 + x.OchiaiScore * 0.5)
            .ThenByDescending(x => x.CoOrderCount)
            .Take(Math.Clamp(maxNeighbors, 1, 100))
            .ToDictionary(x => x.ProductId);

        return new MultiAnchorCoOccurrenceResult(totalOrders, topNeighbors);
    }

    public async Task<IReadOnlyList<ActivePromotionCandidate>> GetActivePromotionsForPersonalizationAsync(
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ActivePromotionCandidate>();

        // 1. Flash Sale Items đang hoạt động và còn suất
        var flashItems = await _context.FlashSaleItems
            .AsNoTracking()
            .Where(fi =>
                fi.FlashSale.IsActive &&
                fi.FlashSale.StartTime <= utcNow &&
                fi.FlashSale.EndTime >= utcNow &&
                fi.SoldQuantity < fi.QuantityLimit &&
                fi.Variant.IsActive &&
                fi.Variant.Product.ProductStatus == ProductStatus.Active &&
                fi.Variant.Product.Shop.IsActive)
            .Take(40)
            .Select(fi => new
            {
                fi.FlashSaleItemId,
                fi.FlashSale.Title,
                fi.Variant.ProductId,
                fi.Variant.Product.ProductName,
                fi.Variant.Product.CategoryId,
                fi.Variant.Product.Category.ParentCategoryId,
                fi.Variant.Product.Category.CategoryName,
                fi.Variant.Product.ShopId,
                fi.Variant.Product.Shop.ShopName,
                fi.Variant.Price,
                fi.SalePrice,
                fi.FlashSale.EndTime,
                ImageUrl = fi.Variant.Product.Images
                    .OrderByDescending(i => i.IsPrimary)
                    .ThenBy(i => i.DisplayOrder)
                    .Select(i => i.ImageUrl)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        foreach (var fi in flashItems)
        {
            results.Add(new ActivePromotionCandidate(
                PromotionType: "FlashSale",
                ReferenceId: fi.FlashSaleItemId,
                Title: fi.Title,
                Code: null,
                ProductId: fi.ProductId,
                ProductName: fi.ProductName,
                CategoryId: fi.CategoryId,
                ParentCategoryId: fi.ParentCategoryId,
                CategoryName: fi.CategoryName,
                ShopId: fi.ShopId,
                ShopName: fi.ShopName,
                OriginalPrice: fi.Price,
                DiscountedPrice: fi.SalePrice,
                MinOrderAmount: null,
                EndTime: fi.EndTime,
                ImageUrl: fi.ImageUrl));
        }

        // 2. Vouchers đang hoạt động và còn lượt
        var vouchers = await _context.Vouchers
            .AsNoTracking()
            .Where(v =>
                v.IsActive &&
                v.StartTime <= utcNow &&
                v.EndTime >= utcNow &&
                v.UsedCount < v.UsageLimit)
            .Take(30)
            .Select(v => new
            {
                v.VoucherId,
                v.Title,
                v.Code,
                v.ShopId,
                ShopName = v.Shop != null ? v.Shop.ShopName : "Toàn sàn KHO SÀN+",
                v.MinOrderAmount,
                v.EndTime
            })
            .ToListAsync(cancellationToken);

        foreach (var v in vouchers)
        {
            results.Add(new ActivePromotionCandidate(
                PromotionType: "Voucher",
                ReferenceId: v.VoucherId,
                Title: v.Title,
                Code: v.Code,
                ProductId: null,
                ProductName: null,
                CategoryId: null,
                ParentCategoryId: null,
                CategoryName: null,
                ShopId: v.ShopId,
                ShopName: v.ShopName,
                OriginalPrice: null,
                DiscountedPrice: null,
                MinOrderAmount: v.MinOrderAmount,
                EndTime: v.EndTime,
                ImageUrl: null));
        }

        return results;
    }

    public Task<bool> ActiveProductExistsAsync(long productId, CancellationToken cancellationToken = default)
        => _context.Products
            .AsNoTracking()
            .AnyAsync(p => p.ProductId == productId && p.ProductStatus == ProductStatus.Active && p.Shop.IsActive, cancellationToken);

    public Task<bool> ActiveCategoryExistsAsync(long categoryId, CancellationToken cancellationToken = default)
        => _context.Categories
            .AsNoTracking()
            .AnyAsync(c => c.CategoryId == categoryId && c.IsActive, cancellationToken);

    public async Task<bool> HasRecentDuplicateEventAsync(
        long? userId,
        string sessionId,
        string eventType,
        long? productId,
        string? searchQuery,
        DateTime sinceUtc,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteBehaviorQuerySafeAsync(
            async ct =>
            {
                var query = _context.UserBehaviorEvents
                    .AsNoTracking()
                    .Where(e => e.EventType == eventType && e.CreatedAt >= sinceUtc);

                if (userId.HasValue)
                {
                    query = query.Where(e => e.UserId == userId.Value);
                }
                else
                {
                    query = query.Where(e => e.SessionId == sessionId && e.UserId == null);
                }

                if (productId.HasValue)
                {
                    query = query.Where(e => e.ProductId == productId.Value);
                }

                if (!string.IsNullOrWhiteSpace(searchQuery))
                {
                    query = query.Where(e => e.SearchQuery == searchQuery);
                }

                return await query.AnyAsync(ct);
            },
            false,
            cancellationToken);
    }

    public async Task AddBehaviorEventAsync(UserBehaviorEvent behaviorEvent, CancellationToken cancellationToken = default)
    {
        await ExecuteBehaviorQuerySafeAsync(
            async ct =>
            {
                _context.UserBehaviorEvents.Add(behaviorEvent);
                await _context.SaveChangesAsync(ct);
                return true;
            },
            false,
            cancellationToken);
    }

    public async Task<int> MergeGuestSessionToUserAsync(
        string sessionId,
        long userId,
        DateTime minCreatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteBehaviorQuerySafeAsync(
            async ct =>
            {
                // Chỉ gộp event có UserId == NULL (ẩn danh) thuộc đúng sessionId trong cửa sổ thời gian cho phép
                var anonymousEvents = await _context.UserBehaviorEvents
                    .Where(e => e.SessionId == sessionId && e.UserId == null && e.CreatedAt >= minCreatedAtUtc)
                    .OrderByDescending(e => e.CreatedAt)
                    .Take(100)
                    .ToListAsync(ct);

                if (anonymousEvents.Count == 0) return 0;

                foreach (var ev in anonymousEvents)
                {
                    ev.UserId = userId;
                }

                await _context.SaveChangesAsync(ct);
                return anonymousEvents.Count;
            },
            0,
            cancellationToken);
    }

    public async Task<IReadOnlyList<RecommendationAnalyticsRow>> GetRecommendationAnalyticsRowsAsync(
        DateTime fromUtc,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteBehaviorQuerySafeAsync(
            async ct => await _context.UserBehaviorEvents
                .AsNoTracking()
                .Where(e => e.CreatedAt >= fromUtc && e.RecommendationSource != null)
                .GroupBy(e => new { Source = e.RecommendationSource!, e.EventType })
                .Select(g => new RecommendationAnalyticsRow(
                    g.Key.Source,
                    g.Key.EventType,
                    g.Count(),
                    g.Select(x => x.SessionId).Distinct().Count()))
                .ToListAsync(ct),
            new List<RecommendationAnalyticsRow>(),
            cancellationToken);
    }

    public async Task<IReadOnlyList<CustomerIntelligenceRawRow>> GetCustomerIntelligenceRowsAsync(
        int lookbackDays = 365,
        int maxCustomers = 200,
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(lookbackDays, 30, 730));
        var behaviorCutoff = DateTime.UtcNow.AddDays(-30);

        var users = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.UserRoles.Any(ur => ur.Role.RoleName == "Customer"))
            .OrderByDescending(u => u.CreatedAt)
            .Take(Math.Clamp(maxCustomers, 1, 250))
            .Select(u => new { u.UserId, u.FullName, u.Email, u.CreatedAt })
            .ToListAsync(cancellationToken);

        if (users.Count == 0)
        {
            return Array.Empty<CustomerIntelligenceRawRow>();
        }

        var userIds = users.Select(u => u.UserId).ToList();

        var orders = await _context.Orders
            .AsNoTracking()
            .Where(o =>
                userIds.Contains(o.CustomerId) &&
                o.CreatedAt >= cutoff &&
                o.OrderStatus != "Cancelled" &&
                o.OrderStatus != "Expired")
            .Select(o => new { o.OrderId, o.CustomerId, o.TotalAmount, o.CreatedAt })
            .ToListAsync(cancellationToken);

        var orderIds = orders.Select(o => o.OrderId).ToList();
        var itemCategories = orderIds.Count > 0
            ? await _context.OrderItems
                .AsNoTracking()
                .Where(oi => orderIds.Contains(oi.SellerOrder.OrderId) && oi.SellerOrder.Status != "Cancelled")
                .Select(oi => new
                {
                    oi.SellerOrder.Order.CustomerId,
                    oi.Variant.Product.CategoryId,
                    oi.Variant.Product.Category.CategoryName
                })
                .ToListAsync(cancellationToken)
            : [];

        var recentBehaviorCounts = await ExecuteBehaviorQuerySafeAsync(
            async ct => await _context.UserBehaviorEvents
                .AsNoTracking()
                .Where(e => e.UserId.HasValue && userIds.Contains(e.UserId.Value) && e.CreatedAt >= behaviorCutoff)
                .GroupBy(e => e.UserId!.Value)
                .ToDictionaryAsync(g => g.Key, g => g.Count(), ct),
            new Dictionary<long, int>(),
            cancellationToken);

        var ordersByUser = orders.GroupBy(o => o.CustomerId).ToDictionary(g => g.Key, g => g.ToList());
        var catsByUser = itemCategories.GroupBy(x => x.CustomerId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<CustomerIntelligenceRawRow>(users.Count);
        foreach (var u in users)
        {
            ordersByUser.TryGetValue(u.UserId, out var uOrders);
            catsByUser.TryGetValue(u.UserId, out var uCats);

            var validOrderCount = uOrders?.Count ?? 0;
            var totalSpent = uOrders?.Sum(o => o.TotalAmount) ?? 0m;
            var lastOrderAt = uOrders is { Count: > 0 } ? uOrders.Max(o => o.CreatedAt) : (DateTime?)null;
            var firstOrderAt = uOrders is { Count: > 0 } ? uOrders.Min(o => o.CreatedAt) : (DateTime?)null;
            var orderDates = uOrders?.Select(o => o.CreatedAt).ToList() ?? new List<DateTime>();

            rows.Add(new CustomerIntelligenceRawRow(
                UserId: u.UserId,
                FullName: u.FullName,
                Email: u.Email,
                RegisteredAt: u.CreatedAt,
                ValidOrderCount: validOrderCount,
                TotalSpent: totalSpent,
                LastOrderAt: lastOrderAt,
                FirstOrderAt: firstOrderAt,
                PurchasedCategoryIds: uCats?.Select(c => c.CategoryId).ToList() ?? new List<long>(),
                PurchasedCategoryNames: uCats?.Select(c => c.CategoryName).ToList() ?? new List<string>(),
                OrderDates: orderDates,
                RecentBehaviorCount: recentBehaviorCounts.GetValueOrDefault(u.UserId, 0)));
        }

        return rows;
    }

    private static IQueryable<BaseCatalogRow> SelectBaseRows(IQueryable<Domain.Entities.Catalog.Product> query)
        => query.Select(p => new BaseCatalogRow(
            p.ProductId,
            p.ProductName,
            p.Description,
            p.ShopId,
            p.Shop.ShopName,
            p.CategoryId,
            p.Category.ParentCategoryId,
            p.Category.CategoryName,
            p.CreatedAt));

    private async Task<IReadOnlyList<EnrichedCatalogCandidate>> BatchEnrichCandidatesAsync(
        IReadOnlyList<BaseCatalogRow> baseRows,
        CancellationToken cancellationToken)
    {
        var productIds = baseRows.Select(r => r.ProductId).Distinct().ToList();
        var utcNow = DateTime.UtcNow;
        var recentCutoff = utcNow.AddDays(-60);

        // Batch 1: Variants
        var variants = await _context.ProductVariants
            .AsNoTracking()
            .Where(v => productIds.Contains(v.ProductId) && v.IsActive)
            .Select(v => new { v.VariantId, v.ProductId, v.VariantName, v.Price })
            .ToListAsync(cancellationToken);

        var variantIds = variants.Select(v => v.VariantId).Distinct().ToList();

        // Batch 2: Images
        var images = await _context.ProductImages
            .AsNoTracking()
            .Where(i => productIds.Contains(i.ProductId))
            .Select(i => new { i.ProductId, i.ImageUrl, i.IsPrimary, i.DisplayOrder })
            .ToListAsync(cancellationToken);

        // Batch 3: Stock Availability
        var availabilityByVariant = new Dictionary<long, int>();
        if (variantIds.Count > 0)
        {
            var stockRows = await _context.VariantAvailabilities
                .AsNoTracking()
                .Where(va => variantIds.Contains(va.VariantId))
                .GroupBy(va => va.VariantId)
                .Select(g => new { VariantId = g.Key, Available = g.Sum(x => x.Available) })
                .ToListAsync(cancellationToken);

            foreach (var s in stockRows)
            {
                availabilityByVariant[s.VariantId] = (int)Math.Clamp(s.Available, 0m, int.MaxValue);
            }
        }

        // Batch 4: Review Ratings
        var reviewStats = await _context.Reviews
            .AsNoTracking()
            .Where(r => r.IsVisible && productIds.Contains(r.OrderItem.Variant.ProductId))
            .GroupBy(r => r.OrderItem.Variant.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                AvgRating = g.Average(x => (double)x.Rating),
                Count = g.Count()
            })
            .ToDictionaryAsync(x => x.ProductId, cancellationToken);

        // Batch 5: Recent Valid Order Counts
        var recentSales = await _context.OrderItems
            .AsNoTracking()
            .Where(oi =>
                productIds.Contains(oi.Variant.ProductId) &&
                oi.SellerOrder.Order.CreatedAt >= recentCutoff &&
                oi.SellerOrder.Order.OrderStatus != "Cancelled" &&
                oi.SellerOrder.Order.OrderStatus != "Expired" &&
                oi.SellerOrder.Status != "Cancelled" &&
                oi.SellerOrder.Status != "Returned")
            .GroupBy(oi => oi.Variant.ProductId)
            .Select(g => new { ProductId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProductId, x => x.Count, cancellationToken);

        // Batch 6: Active Flash Sales
        var flashPriceByProduct = new Dictionary<long, decimal>();
        if (variantIds.Count > 0)
        {
            var flashRows = await _context.FlashSaleItems
                .AsNoTracking()
                .Where(fi =>
                    variantIds.Contains(fi.VariantId) &&
                    fi.FlashSale.IsActive &&
                    fi.FlashSale.StartTime <= utcNow &&
                    fi.FlashSale.EndTime >= utcNow &&
                    fi.SoldQuantity < fi.QuantityLimit)
                .Select(fi => new { fi.Variant.ProductId, fi.SalePrice })
                .ToListAsync(cancellationToken);

            foreach (var f in flashRows)
            {
                if (!flashPriceByProduct.TryGetValue(f.ProductId, out var current) || f.SalePrice < current)
                {
                    flashPriceByProduct[f.ProductId] = f.SalePrice;
                }
            }
        }

        var variantsByProduct = variants.GroupBy(v => v.ProductId).ToDictionary(g => g.Key, g => g.ToList());
        var primaryImageByProduct = images
            .GroupBy(i => i.ProductId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.DisplayOrder).Select(i => i.ImageUrl).FirstOrDefault());

        var result = new List<EnrichedCatalogCandidate>(baseRows.Count);
        foreach (var p in baseRows)
        {
            variantsByProduct.TryGetValue(p.ProductId, out var pVariants);
            var minPrice = pVariants is { Count: > 0 } ? pVariants.Min(v => v.Price) : (decimal?)null;
            var maxPrice = pVariants is { Count: > 0 } ? pVariants.Max(v => v.Price) : (decimal?)null;
            var totalAvailable = pVariants is { Count: > 0 }
                ? pVariants.Sum(v => availabilityByVariant.GetValueOrDefault(v.VariantId, 0))
                : 0;
            var variantNames = pVariants?.Select(v => v.VariantName).Distinct().ToList() ?? new List<string>();

            reviewStats.TryGetValue(p.ProductId, out var rev);
            var hasFlash = flashPriceByProduct.TryGetValue(p.ProductId, out var flashPrice);

            result.Add(new EnrichedCatalogCandidate(
                ProductId: p.ProductId,
                ProductName: p.ProductName,
                Description: p.Description,
                VariantNames: variantNames,
                ShopId: p.ShopId,
                ShopName: p.ShopName,
                CategoryId: p.CategoryId,
                ParentCategoryId: p.ParentCategoryId,
                CategoryName: p.CategoryName,
                PrimaryImageUrl: primaryImageByProduct.GetValueOrDefault(p.ProductId),
                MinPrice: minPrice,
                MaxPrice: maxPrice,
                TotalAvailableQuantity: totalAvailable,
                AverageRating: rev?.AvgRating ?? 0.0,
                ReviewCount: rev?.Count ?? 0,
                RecentOrderCount: recentSales.GetValueOrDefault(p.ProductId, 0),
                HasActiveFlashSale: hasFlash,
                FlashSalePrice: hasFlash ? flashPrice : null,
                CreatedAt: p.CreatedAt));
        }

        return result;
    }

    private async Task<T> ExecuteBehaviorQuerySafeAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        T fallback,
        CancellationToken cancellationToken)
    {
        try
        {
            return await operation(cancellationToken);
        }
        catch (DbException ex) when (ex.Message.Contains("UserBehaviorEvents", StringComparison.OrdinalIgnoreCase) ||
                                     ex.Message.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase) ||
                                     ex.Message.Contains("1146", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Bảng UserBehaviorEvents chưa tồn tại trên CSDL (vui lòng chạy migration 20261130_04_user_behavior_events.sql). Hệ thống tự fallback dùng tín hiệu Orders/Cart/Wishlist/Reviews.");
            return fallback;
        }
    }

    private sealed record BaseCatalogRow(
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
