using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Domain.Constants;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IPersonalizedRecommendationService
{
    Task<ForYouRecommendationsResponseDto> GetForYouAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        int limit = 12,
        CancellationToken cancellationToken = default);

    Task<RecentlyViewedResponseDto> GetRecentlyViewedAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        int limit = 10,
        CancellationToken cancellationToken = default);

    Task<FrequentlyBoughtTogetherResponseDto> GetFrequentlyBoughtTogetherAsync(
        long productId,
        int limit = 6,
        CancellationToken cancellationToken = default);

    Task<SmartCartSuggestionsResponseDto> GetSmartCartSuggestionsAsync(
        long userId,
        int limit = 8,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublicProductListItemDto>> RankPublicSearchItemsAsync(
        IReadOnlyList<PublicProductListItemDto> items,
        string? searchQuery,
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        CancellationToken cancellationToken = default);

    Task<PersonalizedPromotionsResponseDto> GetPersonalizedPromotionsAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        int limit = 10,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Hybrid Recommendation & Ranking Engine 0-token:
/// - Kết hợp Category Affinity, Brand & Technical Attributes, Price Fit, Content Similarity,
///   Co-occurrence (Association Rules: Support/Confidence/Lift + Ochiai), Behavior Score,
///   Review Quality, Popularity và Flash Sale — tất cả chuẩn hóa [0..1] trước khi cộng trọng số.
/// - Duplicate Removal, Out-of-stock Filtering, Recently Purchased Penalty, Shop & Category Diversity Cap,
///   và MatchReason có bằng chứng từ dữ liệu thật.
/// - Cache độc lập theo từng user/session.
/// </summary>
public sealed class PersonalizedRecommendationService : IPersonalizedRecommendationService
{
    // Bản đồ nhóm sản phẩm bổ sung (Complementary Accessories) cho Smart Cart & FBT
    private static readonly Dictionary<string, string[]> ComplementaryKeywordsByAnchor = new(StringComparer.OrdinalIgnoreCase)
    {
        ["laptop"] = ["chuot", "ban phim", "tui", "balo", "gia do", "de tan nhiet", "hub", "sac", "tai nghe", "lot chuot"],
        ["macbook"] = ["chuot", "tui", "hub", "usbc", "sac", "gia do", "tai nghe"],
        ["dien thoai"] = ["op", "cuong luc", "sac", "cap", "tai nghe", "pin du phong", "gia do"],
        ["iphone"] = ["op", "cuong luc", "magsafe", "sac", "cap", "airpods", "tai nghe", "pin du phong"],
        ["may tinh"] = ["chuot", "ban phim", "tai nghe", "lot chuot", "loa", "hub", "cap"],
        ["ban phim"] = ["chuot", "lot chuot", "ke tay", "keycap", "tai nghe"],
        ["chuot"] = ["lot chuot", "ban phim", "tai nghe", "pin"],
        ["ao"] = ["quan", "giay", "mu", "non", "tui", "that lung", "tat", "vo"],
        ["quan"] = ["ao", "that lung", "giay", "tui", "vi"],
        ["giay"] = ["tat", "vo", "day giay", "lot giay", "tui", "balo"],
        ["sua rua mat"] = ["toner", "kem duong", "chong nang", "tay trang", "serum", "mat na"],
        ["kem chong nang"] = ["tay trang", "sua rua mat", "serum", "kem duong"]
    };

    private readonly IPersonalizationRepository _repository;
    private readonly IUserTasteProfileService _profileService;
    private readonly IAppCache _appCache;
    private readonly IRecommendationCacheInvalidator _cacheInvalidator;
    private readonly RecommendationOptions _options;

    public PersonalizedRecommendationService(
        IPersonalizationRepository repository,
        IUserTasteProfileService profileService,
        IAppCache appCache,
        IRecommendationCacheInvalidator cacheInvalidator,
        RecommendationOptions? options = null)
    {
        _repository = repository;
        _profileService = profileService;
        _appCache = appCache;
        _cacheInvalidator = cacheInvalidator;
        _options = options ?? new RecommendationOptions();
    }

    public async Task<ForYouRecommendationsResponseDto> GetForYouAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        int limit = 12,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 24);
        var cleanSession = NormalizeSessionId(sessionId);
        var cleanRecent = SanitizeRecentIds(recentProductIds, _options.MaxRecentProductIdsFromClient);
        var recentKey = cleanRecent.Count > 0 ? string.Join(",", cleanRecent.Take(10)) : "none";

        var cacheKey = BuildScopedCacheKey("for_you", userId, cleanSession, $"l:{safeLimit}:r:{recentKey}");
        var ttl = TimeSpan.FromMinutes(Math.Clamp(_options.RecommendationCacheMinutes, 1, 60));

        return await _appCache.GetOrCreateAsync(
            cacheKey,
            ttl,
            ct => ComputeForYouAsync(userId, cleanSession, cleanRecent, safeLimit, ct),
            cancellationToken);
    }

    public async Task<RecentlyViewedResponseDto> GetRecentlyViewedAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        int limit = 10,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 20);
        var profile = await _profileService.GetProfileAsync(userId, sessionId, recentProductIds, cancellationToken);

        var orderedIds = profile.RecentlyViewedProducts.Take(safeLimit).ToList();
        if (orderedIds.Count == 0)
        {
            return new RecentlyViewedResponseDto();
        }

        var products = await _repository.GetActiveCatalogCandidatesAsync(
            productIds: orderedIds,
            maxCandidates: orderedIds.Count,
            cancellationToken: cancellationToken);

        var byId = products.ToDictionary(p => p.ProductId);
        var result = new List<PersonalizedRecommendationItemDto>(orderedIds.Count);
        foreach (var id in orderedIds)
        {
            if (byId.TryGetValue(id, out var prod))
            {
                result.Add(MapCandidateToDto(
                    prod,
                    score: 100.0,
                    matchReason: "Bạn vừa xem gần đây",
                    source: RecommendationSources.RecentlyViewed));
            }
        }

        return new RecentlyViewedResponseDto { Items = result };
    }

    public async Task<FrequentlyBoughtTogetherResponseDto> GetFrequentlyBoughtTogetherAsync(
        long productId,
        int limit = 6,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 12);
        var cacheKey = $"rec:fbt:p:{productId}:l:{safeLimit}";

        return await _appCache.GetOrCreateAsync(
            cacheKey,
            TimeSpan.FromMinutes(15),
            ct => ComputeFrequentlyBoughtTogetherAsync(productId, safeLimit, ct),
            cancellationToken);
    }

    public async Task<SmartCartSuggestionsResponseDto> GetSmartCartSuggestionsAsync(
        long userId,
        int limit = 8,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 16);
        var ver = _cacheInvalidator.GetUserVersion(userId);
        var cacheKey = $"rec:smart_cart:u:{userId}:v:{ver}:l:{safeLimit}";

        return await _appCache.GetOrCreateAsync(
            cacheKey,
            TimeSpan.FromMinutes(Math.Clamp(_options.RecommendationCacheMinutes, 1, 30)),
            ct => ComputeSmartCartSuggestionsAsync(userId, safeLimit, ct),
            cancellationToken);
    }

    public async Task<IReadOnlyList<PublicProductListItemDto>> RankPublicSearchItemsAsync(
        IReadOnlyList<PublicProductListItemDto> items,
        string? searchQuery,
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        CancellationToken cancellationToken = default)
    {
        if (items.Count <= 1)
        {
            return items;
        }

        var profile = await _profileService.GetProfileAsync(userId, sessionId, recentProductIds, cancellationToken);
        if (profile.IsColdStart)
        {
            return items;
        }

        var queryTokens = TextFeatureExtractor.Tokenize(searchQuery);
        var maxCatWeight = profile.PreferredCategories.Count > 0 ? profile.PreferredCategories.Values.Max() : 1.0;
        var maxShopWeight = profile.PreferredShops.Count > 0 ? profile.PreferredShops.Values.Max() : 1.0;

        // Giữ 65% cho độ khớp truy vấn + tồn kho, chỉ cộng tối đa 35% tín hiệu cá nhân hóa để không làm mất kết quả chính xác
        var scored = items.Select((item, originalIndex) =>
        {
            var features = TextFeatureExtractor.ExtractProductFeatures(item.ProductName, null, null, item.CategoryName);

            var queryRelevance = queryTokens.Count > 0
                ? ComputeQueryRelevance(item.ProductName, features.NameTokens, queryTokens)
                : 0.5;

            var catAffinity = profile.PreferredCategories.TryGetValue(item.CategoryId, out var cw)
                ? Math.Clamp(cw / maxCatWeight, 0.0, 1.0)
                : 0.0;

            var brandAttrAffinity = Math.Max(
                TextFeatureExtractor.ComputeWeightedOverlap(features.Brands, profile.PreferredBrands),
                TextFeatureExtractor.ComputeWeightedOverlap(features.Attributes, profile.PreferredAttributes));

            var priceFit = ComputePriceFit(item.MinPrice, profile.PreferredPriceRange);

            var shopAffinity = profile.PreferredShops.TryGetValue(item.ShopId, out var sw)
                ? Math.Clamp(sw / maxShopWeight, 0.0, 1.0)
                : 0.0;

            var negativePenalty = profile.NegativeProductIds.Contains(item.ProductId) ? 0.40 :
                profile.NegativeShops.ContainsKey(item.ShopId) ? 0.15 : 0.0;

            var personalizationSignal =
                0.35 * catAffinity +
                0.25 * brandAttrAffinity +
                0.25 * priceFit +
                0.15 * shopAffinity -
                negativePenalty;

            var stockBonus = item.InStock ? 0.15 : -0.30;
            var totalScore = 0.65 * queryRelevance + 0.35 * Math.Clamp(personalizationSignal, -0.4, 1.0) + stockBonus;

            return (Item: item, Score: totalScore, OriginalIndex: originalIndex);
        });

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.OriginalIndex)
            .Select(x => x.Item)
            .ToList();
    }

    public async Task<PersonalizedPromotionsResponseDto> GetPersonalizedPromotionsAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        int limit = 10,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 20);
        var profile = await _profileService.GetProfileAsync(userId, sessionId, recentProductIds, cancellationToken);
        var promotions = await _repository.GetActivePromotionsForPersonalizationAsync(DateTime.UtcNow, cancellationToken);

        if (promotions.Count == 0)
        {
            return new PersonalizedPromotionsResponseDto { IsPersonalized = !profile.IsColdStart };
        }

        var maxCat = profile.PreferredCategories.Count > 0 ? profile.PreferredCategories.Values.Max() : 1.0;
        var maxShop = profile.PreferredShops.Count > 0 ? profile.PreferredShops.Values.Max() : 1.0;

        var scored = new List<PersonalizedPromotionItemDto>(promotions.Count);
        foreach (var promo in promotions)
        {
            var score = 0.25;
            var reason = promo.PromotionType == "FlashSale"
                ? "Ưu đãi Flash Sale đang diễn ra"
                : "Mã giảm giá khả dụng trên sàn";

            if (!profile.IsColdStart)
            {
                if (promo.ProductId.HasValue && profile.CartProductIds.Contains(promo.ProductId.Value))
                {
                    score += 0.65;
                    reason = "Đang giảm giá cho sản phẩm trong giỏ hàng của bạn";
                }
                else if (promo.ProductId.HasValue && profile.WishlistProductIds.Contains(promo.ProductId.Value))
                {
                    score += 0.55;
                    reason = "Đang giảm giá cho sản phẩm bạn yêu thích";
                }
                else if (promo.CategoryId.HasValue && profile.PreferredCategories.TryGetValue(promo.CategoryId.Value, out var cw))
                {
                    score += 0.45 * Math.Clamp(cw / maxCat, 0.0, 1.0);
                    reason = $"Ưu đãi thuộc danh mục {promo.CategoryName} bạn quan tâm";
                }
                else if (promo.ShopId.HasValue && profile.PreferredShops.TryGetValue(promo.ShopId.Value, out var sw))
                {
                    score += 0.35 * Math.Clamp(sw / maxShop, 0.0, 1.0);
                    reason = $"Ưu đãi từ gian hàng {promo.ShopName} bạn hay mua";
                }

                if (promo.DiscountedPrice.HasValue && profile.PreferredPriceRange is not null)
                {
                    var fit = ComputePriceFit(promo.DiscountedPrice.Value, profile.PreferredPriceRange);
                    score += 0.15 * fit;
                }
                else if (promo.MinOrderAmount.HasValue && profile.PreferredPriceRange is not null &&
                         promo.MinOrderAmount.Value <= profile.PreferredPriceRange.Max * 1.2m)
                {
                    score += 0.12;
                }
            }

            if (promo.OriginalPrice is > 0 && promo.DiscountedPrice is > 0 && promo.DiscountedPrice < promo.OriginalPrice)
            {
                var discountPct = (double)((promo.OriginalPrice.Value - promo.DiscountedPrice.Value) / promo.OriginalPrice.Value);
                score += Math.Clamp(discountPct * 0.20, 0.0, 0.20);
            }

            scored.Add(new PersonalizedPromotionItemDto
            {
                PromotionType = promo.PromotionType,
                ReferenceId = promo.ReferenceId,
                Title = promo.Title,
                Code = promo.Code,
                ProductId = promo.ProductId,
                ProductName = promo.ProductName,
                CategoryName = promo.CategoryName,
                ShopName = promo.ShopName,
                OriginalPrice = promo.OriginalPrice,
                DiscountedPrice = promo.DiscountedPrice,
                MinOrderAmount = promo.MinOrderAmount,
                EndTime = promo.EndTime,
                ImageUrl = promo.ImageUrl,
                MatchReason = reason,
                Score = Math.Round(Math.Clamp(score, 0.0, 1.0) * 100.0, 1)
            });
        }

        return new PersonalizedPromotionsResponseDto
        {
            IsPersonalized = !profile.IsColdStart,
            Items = scored
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.EndTime)
                .Take(safeLimit)
                .ToList()
        };
    }

    private async Task<ForYouRecommendationsResponseDto> ComputeForYouAsync(
        long? userId,
        string? sessionId,
        List<long> recentProductIds,
        int limit,
        CancellationToken cancellationToken)
    {
        var profile = await _profileService.GetProfileAsync(userId, sessionId, recentProductIds, cancellationToken);

        // Cold-start hoàn toàn: fallback sang Popularity-Based Filtering (bán chạy, đánh giá tốt, còn hàng)
        if (profile.IsColdStart)
        {
            var popular = await GetCachedPopularFallbackAsync(limit, cancellationToken);
            return new ForYouRecommendationsResponseDto
            {
                IsPersonalized = false,
                IsColdStart = true,
                Strategy = RecommendationSources.PopularFallback,
                TopInterestCategories = new List<string>(),
                Items = popular.Take(limit).ToList()
            };
        }

        // 1. Xây dựng tập ứng viên ứng với sở thích + co-occurrence + pool phổ biến để tăng độ khám phá
        var topCategoryIds = profile.PreferredCategories
            .OrderByDescending(kv => kv.Value)
            .Take(8)
            .Select(kv => kv.Key)
            .ToList();

        var topShopIds = profile.PreferredShops
            .OrderByDescending(kv => kv.Value)
            .Take(6)
            .Select(kv => kv.Key)
            .ToList();

        var anchorIds = profile.CartProductIds
            .Concat(profile.WishlistProductIds)
            .Concat(profile.PositiveProductIds)
            .Concat(profile.RecentlyViewedProducts)
            .Distinct()
            .Take(15)
            .ToList();

        var coOccurrenceTask = anchorIds.Count > 0
            ? _repository.GetMultiAnchorCoOccurrenceAsync(anchorIds, lookbackDays: 180, maxNeighbors: 35, cancellationToken)
            : Task.FromResult(new MultiAnchorCoOccurrenceResult(0, new Dictionary<long, AssociationPairStats>()));

        var candidatesTask = _repository.GetActiveCatalogCandidatesAsync(
            categoryIds: topCategoryIds,
            shopIds: topShopIds,
            includeGeneralPool: true,
            maxCandidates: 160,
            cancellationToken: cancellationToken);

        await Task.WhenAll(coOccurrenceTask, candidatesTask);

        var coOccurrence = coOccurrenceTask.Result;
        var candidateMap = candidatesTask.Result.ToDictionary(c => c.ProductId);

        // Nạp thêm các sản phẩm co-occurrence chưa nằm trong pool danh mục/shop
        var missingCoIds = coOccurrence.BestPairByCandidateId.Keys
            .Where(id => !candidateMap.ContainsKey(id))
            .Take(25)
            .ToList();

        if (missingCoIds.Count > 0)
        {
            var extra = await _repository.GetActiveCatalogCandidatesAsync(
                productIds: missingCoIds,
                maxCandidates: missingCoIds.Count,
                cancellationToken: cancellationToken);

            foreach (var prod in extra)
            {
                candidateMap[prod.ProductId] = prod;
            }
        }

        // Lọc cứng: bỏ sản phẩm hết hàng, sản phẩm đã trong giỏ hàng hiện tại, và sản phẩm bị user đánh giá 1-2★
        var excludedIds = new HashSet<long>(profile.CartProductIds);
        foreach (var negId in profile.NegativeProductIds)
        {
            excludedIds.Add(negId);
        }

        var eligibleCandidates = candidateMap.Values
            .Where(c => c.InStock && !excludedIds.Contains(c.ProductId))
            .ToList();

        if (eligibleCandidates.Count == 0)
        {
            var fallback = await GetCachedPopularFallbackAsync(limit, cancellationToken);
            return new ForYouRecommendationsResponseDto
            {
                IsPersonalized = false,
                IsColdStart = true,
                Strategy = RecommendationSources.PopularFallback,
                Items = fallback.Take(limit).ToList()
            };
        }

        // 2. Tính các thống kê chuẩn hóa (tránh 1 tín hiệu thang lớn lấn át toàn bộ tín hiệu khác)
        var maxCatWeight = profile.PreferredCategories.Count > 0 ? profile.PreferredCategories.Values.Max() : 1.0;
        var maxParentWeight = profile.PreferredParentCategories.Count > 0 ? profile.PreferredParentCategories.Values.Max() : 1.0;
        var maxShopWeight = profile.PreferredShops.Count > 0 ? profile.PreferredShops.Values.Max() : 1.0;
        var maxRecentOrders = Math.Max(1, eligibleCandidates.Max(c => c.RecentOrderCount));

        var cartSet = profile.CartProductIds.ToHashSet();
        var scored = new List<ScoredCandidate>(eligibleCandidates.Count);

        foreach (var candidate in eligibleCandidates)
        {
            var features = TextFeatureExtractor.ExtractProductFeatures(
                candidate.ProductName,
                candidate.Description,
                candidate.VariantNames,
                candidate.CategoryName);

            // (a) Category Affinity [0..1]
            var catScore = 0.0;
            if (profile.PreferredCategories.TryGetValue(candidate.CategoryId, out var catW) && maxCatWeight > 0)
            {
                catScore = Math.Clamp(catW / maxCatWeight, 0.0, 1.0);
            }
            else if (candidate.ParentCategoryId.HasValue &&
                     profile.PreferredParentCategories.TryGetValue(candidate.ParentCategoryId.Value, out var parentW) &&
                     maxParentWeight > 0)
            {
                catScore = Math.Clamp(parentW / maxParentWeight, 0.0, 1.0) * 0.65;
            }

            // (b) Brand & Technical Attributes Affinity [0..1]
            var brandOverlap = TextFeatureExtractor.ComputeWeightedOverlap(features.Brands, profile.PreferredBrands);
            var attrOverlap = TextFeatureExtractor.ComputeWeightedOverlap(features.Attributes, profile.PreferredAttributes);
            var brandAttrScore = Math.Clamp(0.55 * brandOverlap + 0.45 * attrOverlap, 0.0, 1.0);

            // (c) Price Fit [0..1]
            var priceFitScore = ComputePriceFit(candidate.MinPrice, profile.PreferredPriceRange);

            // (d) Content Similarity (keywords từ tên/mô tả/biến thể/tìm kiếm) [0..1]
            var contentScore = TextFeatureExtractor.ComputeWeightedOverlap(features.AllKeywords, profile.PreferredKeywords);

            // (e) Collaborative Co-occurrence (Association Rules: Lift + Confidence + Ochiai) [0..1]
            var coScore = 0.0;
            AssociationPairStats? coPair = null;
            if (coOccurrence.BestPairByCandidateId.TryGetValue(candidate.ProductId, out var pair))
            {
                coPair = pair;
                var liftNorm = Math.Clamp((pair.Lift - 1.0) / 3.0, 0.0, 1.0);
                coScore = Math.Clamp(0.45 * pair.OchiaiScore + 0.35 * pair.Confidence + 0.20 * liftNorm, 0.0, 1.0);
                // Ưu tiên đặc biệt nếu mua kèm sản phẩm đang nằm trong giỏ
                if (cartSet.Contains(pair.AnchorProductId))
                {
                    coScore = Math.Clamp(coScore * 1.25, 0.0, 1.0);
                }
            }

            // (f) Behavior & Shop Affinity [0..1]
            var shopScore = profile.PreferredShops.TryGetValue(candidate.ShopId, out var shopW) && maxShopWeight > 0
                ? Math.Clamp(shopW / maxShopWeight, 0.0, 1.0)
                : 0.0;
            var viewedBoost = profile.RecentlyViewedProducts.Contains(candidate.ProductId) ? 0.35 : 0.0;
            var behaviorScore = Math.Clamp(0.65 * shopScore + viewedBoost, 0.0, 1.0);

            // (g) Review Quality (Bayesian average tránh sản phẩm chỉ có 1 review 5★ lấn át) [0..1]
            var bayesianRating = (candidate.AverageRating * candidate.ReviewCount + 3.8 * 3.0) / (candidate.ReviewCount + 3.0);
            var reviewQualityScore = Math.Clamp((bayesianRating - 1.0) / 4.0, 0.0, 1.0);

            // (h) Popularity (log-normalized) [0..1]
            var popularityScore = Math.Clamp(
                Math.Log10(1.0 + candidate.RecentOrderCount) / Math.Log10(1.0 + maxRecentOrders),
                0.0, 1.0);

            // (i) Flash Sale [0..1]
            var flashSaleScore = candidate.HasActiveFlashSale ? 1.0 : 0.0;

            // Tổng trọng số chuẩn hóa
            var weightedSum =
                _options.CategoryAffinityRankWeight * catScore +
                _options.BrandAndAttributeRankWeight * brandAttrScore +
                _options.PriceFitRankWeight * priceFitScore +
                _options.ContentSimilarityRankWeight * contentScore +
                _options.CoOccurrenceRankWeight * coScore +
                _options.BehaviorAffinityRankWeight * behaviorScore +
                _options.ReviewQualityRankWeight * reviewQualityScore +
                _options.PopularityRankWeight * popularityScore +
                _options.FlashSaleRankWeight * flashSaleScore;

            var weightTotal =
                _options.CategoryAffinityRankWeight +
                _options.BrandAndAttributeRankWeight +
                _options.PriceFitRankWeight +
                _options.ContentSimilarityRankWeight +
                _options.CoOccurrenceRankWeight +
                _options.BehaviorAffinityRankWeight +
                _options.ReviewQualityRankWeight +
                _options.PopularityRankWeight +
                _options.FlashSaleRankWeight;

            var normalizedFinal = weightTotal > 0 ? weightedSum / weightTotal : weightedSum;

            // Phạt sản phẩm mới mua trong 14 ngày gần đây (Recently Purchased Penalty)
            if (profile.RecentlyPurchasedProductIds.Contains(candidate.ProductId))
            {
                normalizedFinal -= Math.Clamp(_options.RecentlyPurchasedPenalty, 0.0, 0.6);
            }

            // Phạt shop có trải nghiệm review 1-2★ từ chính user này
            if (profile.NegativeShops.ContainsKey(candidate.ShopId))
            {
                normalizedFinal -= 0.25;
            }

            var finalScore100 = Math.Round(Math.Clamp(normalizedFinal, 0.0, 1.0) * 100.0, 2);
            var reason = DetermineAuthenticMatchReason(
                candidate,
                profile,
                catScore,
                brandAttrScore,
                priceFitScore,
                contentScore,
                coScore,
                coPair,
                cartSet,
                features);

            scored.Add(new ScoredCandidate(
                candidate,
                finalScore100,
                reason,
                coPair?.Confidence,
                coPair?.Lift));
        }

        // 3. Áp dụng Diversity Cap (chống lặp shop & danh mục) + xếp hạng
        var selected = ApplyDiversityCap(
            scored
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Candidate.RecentOrderCount)
                .ThenByDescending(x => x.Candidate.CreatedAt)
                .ToList(),
            limit,
            maxPerShop: Math.Clamp(_options.MaxProductsPerShop, 1, 5),
            maxPerCategory: Math.Clamp(_options.MaxProductsPerCategory, 1, 8),
            source: RecommendationSources.ForYou);

        var topInterests = profile.PreferredCategories
            .OrderByDescending(kv => kv.Value)
            .Take(3)
            .Select(kv => profile.CategoryNames.TryGetValue(kv.Key, out var name) ? name : string.Empty)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct()
            .ToList();

        return new ForYouRecommendationsResponseDto
        {
            IsPersonalized = true,
            IsColdStart = false,
            Strategy = userId.HasValue ? "hybrid_user_profile" : "hybrid_guest_session",
            TopInterestCategories = topInterests,
            Items = selected
        };
    }

    private async Task<FrequentlyBoughtTogetherResponseDto> ComputeFrequentlyBoughtTogetherAsync(
        long productId,
        int limit,
        CancellationToken cancellationToken)
    {
        var anchors = await _repository.GetActiveCatalogCandidatesAsync(
            productIds: [productId],
            maxCandidates: 1,
            cancellationToken: cancellationToken);

        var anchor = anchors.FirstOrDefault();
        if (anchor is null)
        {
            return new FrequentlyBoughtTogetherResponseDto { AnchorProductId = productId };
        }

        var coStats = await _repository.GetMultiAnchorCoOccurrenceAsync(
            [productId],
            lookbackDays: 180,
            maxNeighbors: 30,
            cancellationToken);

        var candidateMap = new Dictionary<long, EnrichedCatalogCandidate>();
        var coIds = coStats.BestPairByCandidateId.Keys.Where(id => id != productId).ToList();
        if (coIds.Count > 0)
        {
            var coProducts = await _repository.GetActiveCatalogCandidatesAsync(
                productIds: coIds,
                maxCandidates: coIds.Count,
                cancellationToken: cancellationToken);
            foreach (var p in coProducts.Where(p => p.InStock))
            {
                candidateMap[p.ProductId] = p;
            }
        }

        // Bổ sung ứng viên phụ kiện tương thích (Complementary) khi đơn hàng mua kèm còn ít
        if (candidateMap.Count < limit)
        {
            var generalPool = await _repository.GetActiveCatalogCandidatesAsync(
                categoryIds: anchor.ParentCategoryId.HasValue ? [anchor.ParentCategoryId.Value, anchor.CategoryId] : [anchor.CategoryId],
                includeGeneralPool: true,
                maxCandidates: 100,
                cancellationToken: cancellationToken);

            foreach (var p in generalPool.Where(p => p.InStock && p.ProductId != productId))
            {
                candidateMap.TryAdd(p.ProductId, p);
            }
        }

        var complementaryKeywords = ResolveComplementaryKeywords([anchor.ProductName, anchor.CategoryName]);
        var anchorPrice = anchor.MinPrice ?? 0m;
        var scored = new List<ScoredCandidate>();

        foreach (var candidate in candidateMap.Values)
        {
            double score = 0;
            string reason;
            double? conf = null;
            double? lift = null;

            if (coStats.BestPairByCandidateId.TryGetValue(candidate.ProductId, out var pair) && pair.CoOrderCount > 0)
            {
                conf = Math.Round(pair.Confidence, 3);
                lift = Math.Round(pair.Lift, 2);
                var liftNorm = Math.Clamp((pair.Lift - 0.5) / 3.0, 0.0, 1.0);
                score = (0.50 * pair.Confidence + 0.30 * pair.OchiaiScore + 0.20 * liftNorm) * 100.0;
                reason = pair.CoOrderCount >= 2
                    ? $"Thường được mua cùng ({pair.CoOrderCount} đơn hàng)"
                    : "Khách mua sản phẩm này cũng đã chọn";
            }
            else
            {
                // Nếu chưa có đơn mua kèm: ưu tiên phụ kiện tương thích KHÁC danh mục lá hoặc giá thấp hơn (cross-sell thực thụ)
                var normalizedName = TextFeatureExtractor.NormalizeText($"{candidate.ProductName} {candidate.CategoryName}");
                var compMatch = complementaryKeywords.Count > 0 &&
                                complementaryKeywords.Any(kw => normalizedName.Contains(kw, StringComparison.OrdinalIgnoreCase));

                if (compMatch && candidate.CategoryId != anchor.CategoryId)
                {
                    score = 72.0;
                    reason = "Phụ kiện tương thích nên mua kèm";
                }
                else if (compMatch)
                {
                    score = 58.0;
                    reason = "Phụ kiện bổ sung phù hợp";
                }
                else if (anchor.ParentCategoryId.HasValue &&
                         candidate.ParentCategoryId == anchor.ParentCategoryId &&
                         candidate.CategoryId != anchor.CategoryId)
                {
                    score = 48.0;
                    reason = $"Kết hợp cùng ngành {candidate.CategoryName}";
                }
                else if (candidate.ShopId == anchor.ShopId && anchorPrice > 0 && (candidate.MinPrice ?? 0m) < anchorPrice)
                {
                    score = 42.0;
                    reason = $"Mua kèm tiết kiệm phí ship cùng shop {anchor.ShopName}";
                }
                else
                {
                    continue;
                }

                if (candidate.HasActiveFlashSale) score += 5.0;
                if (candidate.AverageRating >= 4.0) score += 4.0;
            }

            scored.Add(new ScoredCandidate(candidate, Math.Round(score, 2), reason, conf, lift));
        }

        var selected = ApplyDiversityCap(
            scored.OrderByDescending(x => x.Score).ThenByDescending(x => x.Candidate.RecentOrderCount).ToList(),
            limit,
            maxPerShop: 2,
            maxPerCategory: 3,
            source: RecommendationSources.FrequentlyBoughtTogether);

        return new FrequentlyBoughtTogetherResponseDto
        {
            AnchorProductId = productId,
            Items = selected
        };
    }

    private async Task<SmartCartSuggestionsResponseDto> ComputeSmartCartSuggestionsAsync(
        long userId,
        int limit,
        CancellationToken cancellationToken)
    {
        var signals = await _repository.GetUserSignalsAsync(userId, lookbackDays: 90, cancellationToken);
        var cartItems = signals.CurrentCartItems;

        if (cartItems.Count == 0)
        {
            return new SmartCartSuggestionsResponseDto { CartItemCount = 0 };
        }

        var cartProductIds = cartItems.Select(c => c.ProductId).Distinct().ToList();
        var cartProductSet = cartProductIds.ToHashSet();
        var cartCategorySet = cartItems.Select(c => c.CategoryId).ToHashSet();
        var cartShopSet = cartItems.Select(c => c.ShopId).ToHashSet();
        var avgCartPrice = cartItems.Average(c => c.UnitPrice);

        var complementaryKeywords = ResolveComplementaryKeywords(
            cartItems.SelectMany(c => new[] { c.ProductName, c.CategoryName }));

        var coStatsTask = _repository.GetMultiAnchorCoOccurrenceAsync(
            cartProductIds,
            lookbackDays: 180,
            maxNeighbors: 35,
            cancellationToken);

        var poolTask = _repository.GetActiveCatalogCandidatesAsync(
            shopIds: cartShopSet.Take(5).ToList(),
            includeGeneralPool: true,
            maxCandidates: 150,
            cancellationToken: cancellationToken);

        await Task.WhenAll(coStatsTask, poolTask);

        var coStats = coStatsTask.Result;
        var candidateMap = poolTask.Result
            .Where(p => p.InStock && !cartProductSet.Contains(p.ProductId))
            .ToDictionary(p => p.ProductId);

        var missingCoIds = coStats.BestPairByCandidateId.Keys
            .Where(id => !cartProductSet.Contains(id) && !candidateMap.ContainsKey(id))
            .Take(20)
            .ToList();

        if (missingCoIds.Count > 0)
        {
            var extra = await _repository.GetActiveCatalogCandidatesAsync(
                productIds: missingCoIds,
                maxCandidates: missingCoIds.Count,
                cancellationToken: cancellationToken);
            foreach (var p in extra.Where(p => p.InStock))
            {
                candidateMap[p.ProductId] = p;
            }
        }

        // Bỏ sản phẩm user đánh giá tiêu cực 1-2★
        var negativeProductIds = signals.Reviews
            .Where(r => r.Rating <= 2)
            .Select(r => r.ProductId)
            .ToHashSet();

        var scored = new List<ScoredCandidate>();

        foreach (var candidate in candidateMap.Values)
        {
            if (negativeProductIds.Contains(candidate.ProductId)) continue;

            var score = 0.0;
            string? reason = null;
            double? conf = null;
            double? lift = null;

            // 1. Tín hiệu Co-occurrence mua kèm thật từ lịch sử đơn hàng
            if (coStats.BestPairByCandidateId.TryGetValue(candidate.ProductId, out var pair) && pair.CoOrderCount > 0)
            {
                conf = Math.Round(pair.Confidence, 3);
                lift = Math.Round(pair.Lift, 2);
                score += (0.55 * pair.Confidence + 0.45 * pair.OchiaiScore) * 75.0;
                reason = "Thường được mua kèm sản phẩm trong giỏ";
            }

            // 2. Tín hiệu phụ kiện tương thích (ví dụ: giỏ có Laptop -> gợi ý Chuột/Bàn phím/Túi/Giá đỡ, KHÔNG gợi ý thêm Laptop khác chỉ vì cùng danh mục)
            var normalizedText = TextFeatureExtractor.NormalizeText($"{candidate.ProductName} {candidate.CategoryName} {candidate.Description}");
            var isComplementaryAccessory = complementaryKeywords.Count > 0 &&
                complementaryKeywords.Any(kw => normalizedText.Contains(kw, StringComparison.OrdinalIgnoreCase));

            if (isComplementaryAccessory)
            {
                score += 48.0;
                reason ??= "Phụ kiện tương thích cho sản phẩm trong giỏ";
            }

            // 3. Phạt nặng nếu trùng đúng danh mục chính mà không phải phụ kiện hoặc co-occurrence (tránh gợi ý Laptop khi giỏ đã có Laptop)
            if (cartCategorySet.Contains(candidate.CategoryId) && !isComplementaryAccessory && conf is null)
            {
                score -= 35.0;
            }

            // 4. Điểm cộng nếu cùng shop (tiết kiệm phí ship tách đơn) và giá hợp lý (addon <= 60% giá món chính)
            if (cartShopSet.Contains(candidate.ShopId))
            {
                score += 14.0;
                if (reason is null && candidate.MinPrice is > 0 && candidate.MinPrice.Value <= avgCartPrice * 0.65m)
                {
                    reason = $"Mua kèm gộp đơn cùng shop {candidate.ShopName}";
                }
            }

            if (candidate.MinPrice is > 0 && avgCartPrice > 0 && candidate.MinPrice.Value <= avgCartPrice * 0.55m)
            {
                score += 10.0;
            }

            if (candidate.HasActiveFlashSale) score += 8.0;
            if (candidate.AverageRating >= 4.0) score += 5.0;

            if (score <= 15.0 || reason is null)
            {
                continue;
            }

            scored.Add(new ScoredCandidate(candidate, Math.Round(Math.Clamp(score, 0.0, 100.0), 2), reason, conf, lift));
        }

        var selected = ApplyDiversityCap(
            scored.OrderByDescending(x => x.Score).ThenByDescending(x => x.Candidate.RecentOrderCount).ToList(),
            limit,
            maxPerShop: 3,
            maxPerCategory: 3,
            source: RecommendationSources.SmartCart);

        return new SmartCartSuggestionsResponseDto
        {
            CartItemCount = cartItems.Count,
            Items = selected
        };
    }

    private async Task<IReadOnlyList<PersonalizedRecommendationItemDto>> GetCachedPopularFallbackAsync(
        int limit,
        CancellationToken cancellationToken)
    {
        var cacheKey = $"rec:popular:l:{limit}";
        var ttl = TimeSpan.FromMinutes(Math.Clamp(_options.PopularFallbackCacheMinutes, 5, 60));

        return await _appCache.GetOrCreateAsync(
            cacheKey,
            ttl,
            async ct =>
            {
                var popular = await _repository.GetPopularActiveProductsAsync(
                    limit: Math.Max(limit * 2, 24),
                    lookbackDays: 60,
                    cancellationToken: ct);

                var eligible = popular.Where(p => p.InStock).ToList();
                var maxOrders = Math.Max(1, eligible.Select(p => p.RecentOrderCount).DefaultIfEmpty(1).Max());

                var scored = eligible.Select(p =>
                {
                    var popScore = Math.Log10(1.0 + p.RecentOrderCount) / Math.Log10(1.0 + maxOrders);
                    var ratingScore = ((p.AverageRating * p.ReviewCount + 3.8 * 3.0) / (p.ReviewCount + 3.0)) / 5.0;
                    var freshScore = Math.Max(0.0, 1.0 - (DateTime.UtcNow - p.CreatedAt).TotalDays / 90.0);
                    var flashScore = p.HasActiveFlashSale ? 0.10 : 0.0;
                    var final = Math.Round((0.45 * popScore + 0.30 * ratingScore + 0.15 * freshScore + flashScore) * 100.0, 2);

                    var reason = p.HasActiveFlashSale
                        ? "Đang Flash Sale giá tốt"
                        : p.RecentOrderCount >= 3
                            ? "Sản phẩm bán chạy tại Kho Sàn+"
                            : p.AverageRating >= 4.5 && p.ReviewCount >= 1
                                ? $"Đánh giá cao ({p.AverageRating:0.0}★)"
                                : "Sản phẩm nổi bật còn sẵn hàng";

                    return new ScoredCandidate(p, final, reason, null, null);
                }).OrderByDescending(x => x.Score).ToList();

                return (IReadOnlyList<PersonalizedRecommendationItemDto>)ApplyDiversityCap(
                    scored,
                    limit,
                    maxPerShop: 2,
                    maxPerCategory: 4,
                    source: RecommendationSources.PopularFallback);
            },
            cancellationToken);
    }

    private static string DetermineAuthenticMatchReason(
        EnrichedCatalogCandidate candidate,
        UserTasteProfileDto profile,
        double catScore,
        double brandAttrScore,
        double priceFitScore,
        double contentScore,
        double coScore,
        AssociationPairStats? coPair,
        HashSet<long> cartSet,
        ExtractedProductFeatures features)
    {
        if (coPair is not null && coScore >= 0.30)
        {
            return cartSet.Contains(coPair.AnchorProductId)
                ? "Phù hợp với sản phẩm trong giỏ"
                : "Thường được mua cùng sản phẩm bạn đã chọn";
        }

        if (brandAttrScore >= 0.45)
        {
            var matchedBrand = features.Brands.FirstOrDefault(b => profile.PreferredBrands.ContainsKey(b));
            if (!string.IsNullOrWhiteSpace(matchedBrand))
            {
                var displayBrand = char.ToUpperInvariant(matchedBrand[0]) + matchedBrand[1..];
                return $"Phù hợp thương hiệu {displayBrand} bạn quan tâm";
            }
            return $"Khớp thông số sản phẩm bạn tìm kiếm";
        }

        if (catScore >= 0.45)
        {
            if (profile.FrequentlyPurchasedCategories.ContainsKey(candidate.CategoryId))
            {
                return $"Dựa trên lịch sử mua {candidate.CategoryName}";
            }
            return $"Vì bạn quan tâm {candidate.CategoryName}";
        }

        if (contentScore >= 0.35 && profile.RecentSearchQueries.Count > 0)
        {
            return "Liên quan đến tìm kiếm gần đây của bạn";
        }

        if (priceFitScore >= 0.75 && profile.PreferredPriceRange is not null)
        {
            return "Phù hợp với khoảng giá bạn thường mua";
        }

        if (profile.PreferredShops.ContainsKey(candidate.ShopId))
        {
            return $"Từ gian hàng {candidate.ShopName} bạn quan tâm";
        }

        if (candidate.HasActiveFlashSale)
        {
            return "Ưu đãi Flash Sale đang mở bán";
        }

        return "Gợi ý phù hợp với sở thích của bạn";
    }

    private static double ComputePriceFit(decimal? price, PriceRangeDto? preferredRange)
    {
        if (!price.HasValue || price.Value <= 0 || preferredRange is null || preferredRange.Median <= 0)
        {
            return 0.5;
        }

        var p = price.Value;
        if (p >= preferredRange.Min && p <= preferredRange.Max)
        {
            return 1.0;
        }

        var boundary = p < preferredRange.Min ? preferredRange.Min : preferredRange.Max;
        var distanceRatio = (double)Math.Abs(p - boundary) / (double)Math.Max(preferredRange.Median, 1m);
        return Math.Clamp(1.0 - distanceRatio * 0.85, 0.0, 1.0);
    }

    private static double ComputeQueryRelevance(
        string productName,
        HashSet<string> nameTokens,
        HashSet<string> queryTokens)
    {
        if (queryTokens.Count == 0) return 0.5;
        var matched = queryTokens.Count(qt => nameTokens.Contains(qt));
        var ratio = (double)matched / queryTokens.Count;
        var normalizedName = TextFeatureExtractor.NormalizeText(productName);
        var exactPhraseBonus = queryTokens.Count >= 2 &&
                               normalizedName.Contains(string.Join(" ", queryTokens), StringComparison.OrdinalIgnoreCase)
            ? 0.20
            : 0.0;
        return Math.Clamp(ratio + exactPhraseBonus, 0.0, 1.0);
    }

    private static HashSet<string> ResolveComplementaryKeywords(IEnumerable<string> anchorTexts)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in anchorTexts)
        {
            var normalized = TextFeatureExtractor.NormalizeText(raw);
            foreach (var (anchorKey, complements) in ComplementaryKeywordsByAnchor)
            {
                if (normalized.Contains(anchorKey, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var comp in complements)
                    {
                        result.Add(comp);
                    }
                }
            }
        }
        return result;
    }

    private static List<PersonalizedRecommendationItemDto> ApplyDiversityCap(
        IReadOnlyList<ScoredCandidate> ordered,
        int limit,
        int maxPerShop,
        int maxPerCategory,
        string source)
    {
        var selected = new List<PersonalizedRecommendationItemDto>(limit);
        var seenProductIds = new HashSet<long>();
        var shopCounts = new Dictionary<long, int>();
        var catCounts = new Dictionary<long, int>();
        var deferred = new List<ScoredCandidate>();

        foreach (var entry in ordered)
        {
            if (!seenProductIds.Add(entry.Candidate.ProductId)) continue;

            var sCount = shopCounts.GetValueOrDefault(entry.Candidate.ShopId, 0);
            var cCount = catCounts.GetValueOrDefault(entry.Candidate.CategoryId, 0);

            if (sCount < maxPerShop && cCount < maxPerCategory)
            {
                selected.Add(MapCandidateToDto(entry.Candidate, entry.Score, entry.Reason, source, entry.Confidence, entry.Lift));
                shopCounts[entry.Candidate.ShopId] = sCount + 1;
                catCounts[entry.Candidate.CategoryId] = cCount + 1;
                if (selected.Count >= limit) break;
            }
            else
            {
                deferred.Add(entry);
            }
        }

        if (selected.Count < limit)
        {
            foreach (var entry in deferred)
            {
                selected.Add(MapCandidateToDto(entry.Candidate, entry.Score, entry.Reason, source, entry.Confidence, entry.Lift));
                if (selected.Count >= limit) break;
            }
        }

        return selected;
    }

    private static PersonalizedRecommendationItemDto MapCandidateToDto(
        EnrichedCatalogCandidate c,
        double score,
        string matchReason,
        string source,
        double? confidence = null,
        double? lift = null) => new()
        {
            ProductId = c.ProductId,
            ProductName = c.ProductName,
            ShopId = c.ShopId,
            ShopName = c.ShopName,
            CategoryId = c.CategoryId,
            CategoryName = c.CategoryName,
            PrimaryImageUrl = c.PrimaryImageUrl,
            MinPrice = c.MinPrice,
            MaxPrice = c.MaxPrice,
            InStock = c.InStock,
            TotalAvailableQuantity = c.TotalAvailableQuantity,
            AverageRating = Math.Round(c.AverageRating, 1),
            ReviewCount = c.ReviewCount,
            HasActiveFlashSale = c.HasActiveFlashSale,
            FlashSalePrice = c.FlashSalePrice,
            MatchReason = matchReason,
            RecommendationSource = source,
            Score = score,
            Confidence = confidence,
            Lift = lift
        };

    private string BuildScopedCacheKey(string feature, long? userId, string? sessionId, string suffix)
    {
        if (userId.HasValue && userId.Value > 0)
        {
            var ver = _cacheInvalidator.GetUserVersion(userId.Value);
            return $"rec:{feature}:u:{userId.Value}:v:{ver}:{suffix}";
        }

        if (!string.IsNullOrEmpty(sessionId))
        {
            var ver = _cacheInvalidator.GetSessionVersion(sessionId);
            return $"rec:{feature}:s:{sessionId}:v:{ver}:{suffix}";
        }

        return $"rec:{feature}:anon:{suffix}";
    }

    private static string? NormalizeSessionId(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return null;
        var trimmed = sessionId.Trim();
        return trimmed.Length <= 64 ? trimmed : trimmed[..64];
    }

    private static List<long> SanitizeRecentIds(IReadOnlyCollection<long>? recentIds, int maxCount)
    {
        if (recentIds is null || recentIds.Count == 0) return new List<long>();
        var list = new List<long>();
        var seen = new HashSet<long>();
        foreach (var id in recentIds)
        {
            if (id > 0 && seen.Add(id))
            {
                list.Add(id);
                if (list.Count >= Math.Clamp(maxCount, 1, 30)) break;
            }
        }
        return list;
    }

    private sealed record ScoredCandidate(
        EnrichedCatalogCandidate Candidate,
        double Score,
        string Reason,
        double? Confidence,
        double? Lift);
}
