using System.Text;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Domain.Constants;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IUserTasteProfileService
{
    Task<UserTasteProfileDto> GetProfileAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        CancellationToken cancellationToken = default);

    string BuildCompactPromptContext(UserTasteProfileDto profile);
}

/// <summary>
/// Xây dựng hồ sơ sở thích từng khách hàng (User Taste Profile) từ dữ liệu thật:
/// - Lịch sử mua hàng hợp lệ (không hủy/hoàn tiền), giỏ hàng hiện tại (tín hiệu riêng),
///   wishlist, reviews (phân tách tích cực 4-5★ & tiêu cực 1-2★) và UserBehaviorEvents.
/// - Áp dụng công thức Time Decay: Score(t) = Weight * 2^(-t / H).
/// - Cache độc lập theo UserId / SessionId kết hợp version token từ IRecommendationCacheInvalidator.
/// </summary>
public sealed class UserTasteProfileService : IUserTasteProfileService
{
    private readonly IPersonalizationRepository _repository;
    private readonly IAppCache _appCache;
    private readonly IRecommendationCacheInvalidator _cacheInvalidator;
    private readonly RecommendationOptions _options;

    public UserTasteProfileService(
        IPersonalizationRepository repository,
        IAppCache appCache,
        IRecommendationCacheInvalidator cacheInvalidator,
        RecommendationOptions? options = null)
    {
        _repository = repository;
        _appCache = appCache;
        _cacheInvalidator = cacheInvalidator;
        _options = options ?? new RecommendationOptions();
    }

    public static double ComputeTimeDecayedScore(double weight, TimeSpan elapsed, double halfLifeDays)
    {
        if (halfLifeDays <= 0)
        {
            return weight;
        }

        var days = Math.Max(0.0, elapsed.TotalDays);
        return weight * Math.Pow(2.0, -days / halfLifeDays);
    }

    public async Task<UserTasteProfileDto> GetProfileAsync(
        long? userId,
        string? sessionId = null,
        IReadOnlyCollection<long>? recentProductIds = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedSession = NormalizeSessionId(sessionId);
        var sanitizedRecent = SanitizeRecentIds(recentProductIds, _options.MaxRecentProductIdsFromClient);
        var recentKeyPart = sanitizedRecent.Count > 0
            ? string.Join(",", sanitizedRecent.Take(10))
            : "none";

        string cacheKey;
        if (userId.HasValue && userId.Value > 0)
        {
            var ver = _cacheInvalidator.GetUserVersion(userId.Value);
            cacheKey = $"rec:profile:u:{userId.Value}:v:{ver}:r:{recentKeyPart}";
        }
        else if (!string.IsNullOrEmpty(normalizedSession))
        {
            var ver = _cacheInvalidator.GetSessionVersion(normalizedSession);
            cacheKey = $"rec:profile:s:{normalizedSession}:v:{ver}:r:{recentKeyPart}";
        }
        else if (sanitizedRecent.Count > 0)
        {
            cacheKey = $"rec:profile:anon:r:{recentKeyPart}";
        }
        else
        {
            return new UserTasteProfileDto
            {
                IsColdStart = true,
                GeneratedAtUtc = DateTime.UtcNow
            };
        }

        var ttl = TimeSpan.FromMinutes(Math.Clamp(_options.ProfileCacheMinutes, 1, 60));
        return await _appCache.GetOrCreateAsync(
            cacheKey,
            ttl,
            ct => ComputeProfileAsync(userId, normalizedSession, sanitizedRecent, ct),
            cancellationToken);
    }

    public string BuildCompactPromptContext(UserTasteProfileDto profile)
    {
        if (profile.IsColdStart)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("<user_profile>");

        var topCategories = profile.PreferredCategories
            .OrderByDescending(kv => kv.Value)
            .Take(4)
            .Select(kv => profile.CategoryNames.TryGetValue(kv.Key, out var name) ? name : $"Danh mục #{kv.Key}")
            .Distinct()
            .ToList();
        if (topCategories.Count > 0)
        {
            sb.AppendLine("Customer interests:");
            foreach (var cat in topCategories)
            {
                sb.AppendLine($"- {SanitizeForPrompt(cat)}");
            }
        }

        var topBrands = profile.PreferredBrands
            .OrderByDescending(kv => kv.Value)
            .Take(4)
            .Select(kv => kv.Key)
            .ToList();
        if (topBrands.Count > 0)
        {
            sb.AppendLine($"Preferred brands: {SanitizeForPrompt(string.Join(", ", topBrands))}");
        }

        if (profile.PreferredPriceRange is not null && profile.PreferredPriceRange.Max > 0)
        {
            sb.AppendLine(
                $"Preferred budget: {profile.PreferredPriceRange.Min:N0} - {profile.PreferredPriceRange.Max:N0} VND (median ~{profile.PreferredPriceRange.Median:N0} VND)");
        }

        if (profile.CartProductNames.Count > 0)
        {
            sb.AppendLine("Current cart:");
            foreach (var name in profile.CartProductNames.Take(4))
            {
                sb.AppendLine($"- {SanitizeForPrompt(name)}");
            }
        }

        if (profile.WishlistProductNames.Count > 0)
        {
            sb.AppendLine("Wishlist:");
            foreach (var name in profile.WishlistProductNames.Take(4))
            {
                sb.AppendLine($"- {SanitizeForPrompt(name)}");
            }
        }

        if (profile.RecentSearchQueries.Count > 0)
        {
            sb.AppendLine($"Recent searches: {SanitizeForPrompt(string.Join(", ", profile.RecentSearchQueries.Take(4)))}");
        }

        if (profile.TotalValidPurchases > 0)
        {
            sb.AppendLine($"Completed/active order items in last 180d: {profile.TotalValidPurchases}");
        }

        sb.AppendLine("</user_profile>");
        return sb.ToString();
    }

    private async Task<UserTasteProfileDto> ComputeProfileAsync(
        long? userId,
        string? sessionId,
        List<long> recentProductIds,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var profile = new UserTasteProfileDto
        {
            UserId = userId,
            SessionId = sessionId,
            GeneratedAtUtc = now
        };

        var weightedPrices = new List<(decimal Price, double Weight)>();

        // 1. Lấy tín hiệu DB (User đã đăng nhập vs Guest theo SessionId)
        UserSignalsSnapshot signals;
        if (userId.HasValue && userId.Value > 0)
        {
            signals = await _repository.GetUserSignalsAsync(userId.Value, lookbackDays: 180, cancellationToken);
        }
        else
        {
            var sessionEvents = !string.IsNullOrEmpty(sessionId)
                ? await _repository.GetSessionBehaviorEventsAsync(sessionId, lookbackDays: 30, maxEvents: 120, cancellationToken)
                : Array.Empty<UserBehaviorSignalRow>();

            signals = new UserSignalsSnapshot(
                Purchases: Array.Empty<UserPurchaseSignalRow>(),
                CurrentCartItems: Array.Empty<UserCartSignalRow>(),
                WishlistItems: Array.Empty<UserWishlistSignalRow>(),
                Reviews: Array.Empty<UserReviewSignalRow>(),
                BehaviorEvents: sessionEvents);
        }

        // 2. Xử lý Lịch sử mua hàng hợp lệ (Time Decay H = 90 ngày)
        var recentPurchaseCutoff = now.AddDays(-Math.Max(1, _options.RecentlyPurchasedWindowDays));
        foreach (var purchase in signals.Purchases)
        {
            var qtyFactor = Math.Min(2.0, 1.0 + Math.Log2(Math.Max(1, purchase.Quantity)) * 0.35);
            var decayed = ComputeTimeDecayedScore(
                _options.PurchaseWeight * qtyFactor,
                now - purchase.PurchasedAt,
                _options.PurchaseHalfLifeDays);

            AddCategorySignal(profile, purchase.CategoryId, purchase.ParentCategoryId, purchase.CategoryName, decayed);
            AddWeight(profile.PreferredShops, purchase.ShopId, decayed * 0.8);
            profile.PositiveProductIds.Add(purchase.ProductId);
            profile.TotalValidPurchases++;

            profile.FrequentlyPurchasedCategories[purchase.CategoryId] =
                profile.FrequentlyPurchasedCategories.GetValueOrDefault(purchase.CategoryId, 0) + 1;

            if (purchase.PurchasedAt >= recentPurchaseCutoff)
            {
                profile.RecentlyPurchasedProductIds.Add(purchase.ProductId);
            }

            if (purchase.UnitPrice > 0)
            {
                weightedPrices.Add((purchase.UnitPrice, decayed));
            }

            ApplyTextFeatures(profile, purchase.ProductName, purchase.Description, [purchase.VariantName], purchase.CategoryName, decayed);
        }

        // 3. Xử lý Giỏ hàng HIỆN TẠI (tín hiệu riêng nóng nhất, không bị lẫn lịch sử thêm giỏ cũ)
        foreach (var cartItem in signals.CurrentCartItems)
        {
            var decayed = ComputeTimeDecayedScore(
                _options.ActiveCartBoostWeight,
                now - cartItem.AddedAt,
                _options.AddToCartHalfLifeDays);

            // Đảm bảo item còn nằm trong giỏ luôn giữ tín hiệu tối thiểu mạnh
            var effectiveWeight = Math.Max(decayed, _options.AddToCartWeight * 0.75);

            AddCategorySignal(profile, cartItem.CategoryId, cartItem.ParentCategoryId, cartItem.CategoryName, effectiveWeight);
            AddWeight(profile.PreferredShops, cartItem.ShopId, effectiveWeight * 0.6);
            profile.PositiveProductIds.Add(cartItem.ProductId);

            if (!profile.CartProductIds.Contains(cartItem.ProductId))
            {
                profile.CartProductIds.Add(cartItem.ProductId);
                profile.CartProductNames.Add(cartItem.ProductName);
            }

            if (cartItem.UnitPrice > 0)
            {
                weightedPrices.Add((cartItem.UnitPrice, effectiveWeight));
            }

            ApplyTextFeatures(profile, cartItem.ProductName, cartItem.Description, [cartItem.VariantName], cartItem.CategoryName, effectiveWeight);
        }

        // 4. Xử lý Wishlist (Time Decay H = 30 ngày)
        foreach (var wish in signals.WishlistItems)
        {
            var decayed = ComputeTimeDecayedScore(
                _options.WishlistWeight,
                now - wish.AddedAt,
                _options.WishlistHalfLifeDays);

            AddCategorySignal(profile, wish.CategoryId, wish.ParentCategoryId, wish.CategoryName, decayed);
            AddWeight(profile.PreferredShops, wish.ShopId, decayed * 0.7);
            profile.PositiveProductIds.Add(wish.ProductId);

            if (!profile.WishlistProductIds.Contains(wish.ProductId))
            {
                profile.WishlistProductIds.Add(wish.ProductId);
                profile.WishlistProductNames.Add(wish.ProductName);
            }

            if (wish.MinPrice is > 0)
            {
                weightedPrices.Add((wish.MinPrice.Value, decayed));
            }

            ApplyTextFeatures(profile, wish.ProductName, wish.Description, null, wish.CategoryName, decayed);
        }

        // 5. Xử lý Reviews (4-5★ tích cực; 1-2★ tiêu cực áp đúng ProductId & ShopId)
        foreach (var review in signals.Reviews)
        {
            if (review.Rating >= 4)
            {
                var ratingBoost = review.Rating == 5 ? 1.15 : 1.0;
                var decayed = ComputeTimeDecayedScore(
                    _options.PositiveReviewWeight * ratingBoost,
                    now - review.CreatedAt,
                    _options.ReviewHalfLifeDays);

                AddWeight(profile.PreferredCategories, review.CategoryId, decayed);
                if (review.ParentCategoryId.HasValue)
                {
                    AddWeight(profile.PreferredParentCategories, review.ParentCategoryId.Value, decayed * 0.5);
                }
                AddWeight(profile.PreferredShops, review.ShopId, decayed);
                profile.PositiveProductIds.Add(review.ProductId);
                ApplyTextFeatures(profile, review.ProductName, null, null, null, decayed);
            }
            else if (review.Rating <= 2)
            {
                var severity = review.Rating == 1 ? 1.25 : 1.0;
                var penalty = Math.Abs(ComputeTimeDecayedScore(
                    _options.NegativeReviewPenalty * severity,
                    now - review.CreatedAt,
                    _options.ReviewHalfLifeDays));

                profile.NegativeProductIds.Add(review.ProductId);
                AddWeight(profile.NegativeShops, review.ShopId, penalty);
            }
        }

        // 6. Xử lý UserBehaviorEvents (ViewProduct, Search, ClickRecommendation, AddToCart/AddWishlist lịch sử)
        var viewedOrdered = new List<long>();
        var viewedSeen = new HashSet<long>();
        var behaviorProductWeights = new Dictionary<long, double>();

        foreach (var ev in signals.BehaviorEvents.OrderByDescending(e => e.CreatedAt))
        {
            if (ev.EventType.Equals(BehaviorEventTypes.Search, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(ev.SearchQuery))
            {
                var q = ev.SearchQuery.Trim();
                if (!profile.RecentSearchQueries.Contains(q, StringComparer.OrdinalIgnoreCase) &&
                    profile.RecentSearchQueries.Count < 10)
                {
                    profile.RecentSearchQueries.Add(q);
                }

                var decayed = ComputeTimeDecayedScore(_options.SearchWeight, now - ev.CreatedAt, _options.SearchHalfLifeDays);
                var searchFeatures = TextFeatureExtractor.ExtractProductFeatures(q, null);
                foreach (var kw in searchFeatures.AllKeywords) AddWeight(profile.PreferredKeywords, kw, decayed);
                foreach (var br in searchFeatures.Brands) AddWeight(profile.PreferredBrands, br, decayed * 1.4);
                foreach (var attr in searchFeatures.Attributes) AddWeight(profile.PreferredAttributes, attr, decayed * 1.2);
                continue;
            }

            if (ev.ProductId.HasValue && ev.ProductId.Value > 0)
            {
                var pid = ev.ProductId.Value;
                if (ev.EventType.Equals(BehaviorEventTypes.ViewProduct, StringComparison.OrdinalIgnoreCase) &&
                    viewedSeen.Add(pid) && viewedOrdered.Count < 20)
                {
                    viewedOrdered.Add(pid);
                }

                var (weight, halfLife) = ev.EventType switch
                {
                    BehaviorEventTypes.AddToCart => (_options.AddToCartWeight * 0.65, _options.AddToCartHalfLifeDays),
                    BehaviorEventTypes.AddWishlist => (_options.WishlistWeight * 0.65, _options.WishlistHalfLifeDays),
                    BehaviorEventTypes.ClickRecommendation => (_options.ClickRecommendationWeight, _options.ProductViewHalfLifeDays),
                    BehaviorEventTypes.ViewProduct => (_options.ProductViewWeight, _options.ProductViewHalfLifeDays),
                    _ => (0.0, 1.0)
                };

                if (weight > 0)
                {
                    var decayed = ComputeTimeDecayedScore(weight, now - ev.CreatedAt, halfLife);
                    AddWeight(behaviorProductWeights, pid, decayed);
                }
            }
            else if (ev.CategoryId.HasValue && ev.CategoryId.Value > 0)
            {
                var decayed = ComputeTimeDecayedScore(_options.ProductViewWeight, now - ev.CreatedAt, _options.ProductViewHalfLifeDays);
                AddWeight(profile.PreferredCategories, ev.CategoryId.Value, decayed);
            }
        }

        // Kết hợp recentProductIds do FE gửi (ưu tiên mới nhất, chống trùng)
        foreach (var recentId in recentProductIds)
        {
            if (viewedSeen.Add(recentId) && viewedOrdered.Count < 20)
            {
                viewedOrdered.Add(recentId);
            }

            if (!behaviorProductWeights.ContainsKey(recentId))
            {
                behaviorProductWeights[recentId] = _options.ProductViewWeight * 0.85;
            }
        }

        profile.RecentlyViewedProducts = viewedOrdered;

        // Nạp thông tin catalog cho các sản phẩm từ behavior/recent để trích xuất Category/Brand/Price/Attributes (1 batch query, không N+1)
        if (behaviorProductWeights.Count > 0)
        {
            var topBehaviorProductIds = behaviorProductWeights
                .OrderByDescending(kv => kv.Value)
                .Take(25)
                .Select(kv => kv.Key)
                .ToList();

            var behaviorCatalogProducts = await _repository.GetActiveCatalogCandidatesAsync(
                productIds: topBehaviorProductIds,
                maxCandidates: 25,
                cancellationToken: cancellationToken);

            foreach (var prod in behaviorCatalogProducts)
            {
                if (!behaviorProductWeights.TryGetValue(prod.ProductId, out var weight)) continue;

                AddCategorySignal(profile, prod.CategoryId, prod.ParentCategoryId, prod.CategoryName, weight);
                AddWeight(profile.PreferredShops, prod.ShopId, weight * 0.45);
                if (!profile.NegativeProductIds.Contains(prod.ProductId))
                {
                    profile.PositiveProductIds.Add(prod.ProductId);
                }

                if (prod.MinPrice is > 0)
                {
                    weightedPrices.Add((prod.MinPrice.Value, weight));
                }

                ApplyTextFeatures(profile, prod.ProductName, prod.Description, prod.VariantNames, prod.CategoryName, weight);
            }
        }

        // 7. Tính PreferredPriceRange (weighted percentiles tránh nhiễu bởi 1 đơn hàng ngoại lai)
        if (weightedPrices.Count > 0)
        {
            profile.PreferredPriceRange = ComputeWeightedPriceRange(weightedPrices);
        }

        // 8. Cắt gọn từ khóa & thuộc tính để tránh phình bộ nhớ cache
        TrimTopEntries(profile.PreferredKeywords, 40);
        TrimTopEntries(profile.PreferredAttributes, 30);
        TrimTopEntries(profile.PreferredBrands, 15);
        TrimTopEntries(profile.PreferredShops, 20);
        TrimTopEntries(profile.PreferredCategories, 20);

        profile.IsColdStart =
            profile.PreferredCategories.Count == 0 &&
            profile.PreferredKeywords.Count == 0 &&
            profile.PositiveProductIds.Count == 0;

        return profile;
    }

    private static void AddCategorySignal(
        UserTasteProfileDto profile,
        long categoryId,
        long? parentCategoryId,
        string categoryName,
        double weight)
    {
        AddWeight(profile.PreferredCategories, categoryId, weight);
        if (!string.IsNullOrWhiteSpace(categoryName))
        {
            profile.CategoryNames[categoryId] = categoryName;
        }

        if (parentCategoryId.HasValue && parentCategoryId.Value > 0)
        {
            AddWeight(profile.PreferredParentCategories, parentCategoryId.Value, weight * 0.55);
        }
    }

    private static void ApplyTextFeatures(
        UserTasteProfileDto profile,
        string productName,
        string? description,
        IEnumerable<string>? variantNames,
        string? categoryName,
        double weight)
    {
        var features = TextFeatureExtractor.ExtractProductFeatures(productName, description, variantNames, categoryName);
        foreach (var brand in features.Brands)
        {
            AddWeight(profile.PreferredBrands, brand, weight * 1.25);
        }

        foreach (var attr in features.Attributes)
        {
            AddWeight(profile.PreferredAttributes, attr, weight);
        }

        foreach (var kw in features.NameTokens)
        {
            AddWeight(profile.PreferredKeywords, kw, weight);
        }

        foreach (var kw in features.AllKeywords.Except(features.NameTokens, StringComparer.OrdinalIgnoreCase).Take(12))
        {
            AddWeight(profile.PreferredKeywords, kw, weight * 0.45);
        }
    }

    private static PriceRangeDto ComputeWeightedPriceRange(List<(decimal Price, double Weight)> items)
    {
        var ordered = items.OrderBy(x => x.Price).ToList();
        var totalWeight = ordered.Sum(x => Math.Max(0.01, x.Weight));

        decimal Quantile(double q)
        {
            var target = totalWeight * q;
            var acc = 0.0;
            foreach (var item in ordered)
            {
                acc += Math.Max(0.01, item.Weight);
                if (acc >= target) return item.Price;
            }
            return ordered[^1].Price;
        }

        var p20 = Quantile(0.20);
        var p50 = Quantile(0.50);
        var p80 = Quantile(0.80);

        // Mở biên nhẹ ±20% quanh p20..p80 nếu user chỉ có 1-2 mức giá
        var min = p20 == p80 ? Math.Max(0m, Math.Round(p50 * 0.75m, 0)) : Math.Round(p20, 0);
        var max = p20 == p80 ? Math.Round(p50 * 1.35m, 0) : Math.Round(p80, 0);

        return new PriceRangeDto
        {
            Min = min,
            Max = Math.Max(min, max),
            Median = Math.Round(p50, 0)
        };
    }

    private static void AddWeight<TKey>(Dictionary<TKey, double> dict, TKey key, double delta)
        where TKey : notnull
    {
        if (delta == 0) return;
        dict[key] = dict.GetValueOrDefault(key, 0.0) + delta;
    }

    private static void TrimTopEntries<TKey>(Dictionary<TKey, double> dict, int maxEntries)
        where TKey : notnull
    {
        if (dict.Count <= maxEntries) return;
        var keep = dict.OrderByDescending(kv => kv.Value).Take(maxEntries).ToList();
        dict.Clear();
        foreach (var kv in keep)
        {
            dict[kv.Key] = kv.Value;
        }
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
        var result = new List<long>();
        var seen = new HashSet<long>();
        foreach (var id in recentIds)
        {
            if (id > 0 && seen.Add(id))
            {
                result.Add(id);
                if (result.Count >= Math.Clamp(maxCount, 1, 30)) break;
            }
        }
        return result;
    }

    private static string SanitizeForPrompt(string input)
        => input
            .Replace("<", "[", StringComparison.Ordinal)
            .Replace(">", "]", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
}
