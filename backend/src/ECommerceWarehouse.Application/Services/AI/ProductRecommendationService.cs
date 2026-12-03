using System.Globalization;
using System.Text;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Thuật toán gợi ý sản phẩm liên quan 0-token kết hợp:
/// 1) Item-based Co-occurrence (Cosine/Ochiai trên đơn hàng mua kèm).
/// 2) Content-Based Scoring (danh mục lá/cha, tương đồng khoảng giá, Jaccard tên SP, cùng shop, còn hàng).
/// 3) Diversity Cap tối đa 3 sản phẩm cùng 1 shop + IMemoryCache 15 phút.
/// </summary>
public sealed class ProductRecommendationService : IProductRecommendationService
{
    private static readonly HashSet<string> VietnameseStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "cua", "cho", "va", "voi", "cac", "nhung", "mot", "cai", "bo", "san", "pham",
        "cao", "cap", "chinh", "hang", "moi", "dep", "gia", "re", "tot", "loai", "mau", "size"
    };

    private readonly IAiCatalogQueryRepository _catalogQueryRepository;
    private readonly IAppCache _appCache;

    public ProductRecommendationService(
        IAiCatalogQueryRepository catalogQueryRepository,
        IAppCache appCache)
    {
        _catalogQueryRepository = catalogQueryRepository;
        _appCache = appCache;
    }

    public async Task<IReadOnlyList<RelatedProductItemDto>> GetRelatedProductsAsync(
        long productId,
        int limit = 8,
        CancellationToken cancellationToken = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 16);
        var cacheKey = $"related:p:{productId}:l:{safeLimit}";

        return await _appCache.GetOrCreateAsync(
            cacheKey,
            TimeSpan.FromMinutes(15),
            ct => ComputeRelatedProductsAsync(productId, safeLimit, ct),
            cancellationToken);
    }

    private async Task<IReadOnlyList<RelatedProductItemDto>> ComputeRelatedProductsAsync(
        long productId,
        int limit,
        CancellationToken cancellationToken)
    {
        var anchor = await _catalogQueryRepository.GetActiveProductAnchorAsync(productId, cancellationToken);
        if (anchor is null)
        {
            throw new NotFoundException($"Không tìm thấy sản phẩm đang bán #{productId}.");
        }

        // 1. Tín hiệu Co-occurrence (đơn hàng mua kèm)
        var coStats = await _catalogQueryRepository.GetProductCoOccurrenceAsync(
            productId,
            lookbackDays: 180,
            maxNeighbors: 25,
            cancellationToken: cancellationToken);

        // 2. Tập ứng viên: hợp giữa nhóm mua kèm và nhóm tương đồng nội dung
        var contentCandidates = await _catalogQueryRepository.GetContentRelatedCandidatesAsync(
            excludeProductId: anchor.ProductId,
            categoryId: anchor.CategoryId,
            parentCategoryId: anchor.ParentCategoryId,
            shopId: anchor.ShopId,
            maxCandidates: 60,
            cancellationToken: cancellationToken);

        var candidatesById = contentCandidates.ToDictionary(c => c.ProductId);

        var missingCoIds = coStats.CoOrderCountsByProductId.Keys
            .Where(id => id != anchor.ProductId && !candidatesById.ContainsKey(id))
            .ToList();

        if (missingCoIds.Count > 0)
        {
            var extraCoCandidates = await _catalogQueryRepository.GetActiveProductsByIdsAsync(
                missingCoIds,
                cancellationToken);
            foreach (var extra in extraCoCandidates)
            {
                candidatesById[extra.ProductId] = extra;
            }
        }

        if (candidatesById.Count == 0)
        {
            return Array.Empty<RelatedProductItemDto>();
        }

        var anchorFeatures = TextFeatureExtractor.ExtractProductFeatures(anchor.ProductName, null);
        var hasCoData = coStats.AnchorOrderCount > 0 && coStats.CoOrderCountsByProductId.Count > 0;

        // 3. Chấm điểm từng ứng viên
        var scored = new List<(CatalogCandidateProjection Candidate, double FinalScore, string Reason)>(candidatesById.Count);

        foreach (var candidate in candidatesById.Values)
        {
            var (contentScore, contentReason) = ComputeContentScore(anchor, anchorFeatures, candidate);

            var coScore = 0.0;
            if (hasCoData && coStats.CoOrderCountsByProductId.TryGetValue(candidate.ProductId, out var coCount) && coCount > 0)
            {
                var neighborTotal = Math.Max(coCount, coStats.TotalOrderCountsByProductId.GetValueOrDefault(candidate.ProductId, coCount));
                var denom = Math.Sqrt((double)coStats.AnchorOrderCount * neighborTotal);
                if (denom > 0)
                {
                    coScore = Math.Clamp(coCount / denom, 0.0, 1.0);
                }
            }

            double finalScore;
            string reason;
            if (hasCoData)
            {
                finalScore = 0.55 * (coScore * 100.0) + 0.45 * contentScore;
                reason = coScore > 0 ? "Thường được mua cùng" : contentReason;
            }
            else
            {
                finalScore = contentScore;
                reason = contentReason;
            }

            scored.Add((candidate, Math.Round(finalScore, 2), reason));
        }

        var ordered = scored
            .OrderByDescending(x => x.FinalScore)
            .ThenByDescending(x => x.Candidate.InStock)
            .ThenByDescending(x => x.Candidate.CreatedAt)
            .ToList();

        // 4. Diversity Cap: mỗi shop tối đa 3 SP trong danh sách chính; bổ sung phần dư nếu chưa đủ limit
        var selected = new List<RelatedProductItemDto>(limit);
        var shopCounts = new Dictionary<long, int>();
        var deferred = new List<(CatalogCandidateProjection Candidate, double FinalScore, string Reason)>();

        foreach (var entry in ordered)
        {
            var count = shopCounts.GetValueOrDefault(entry.Candidate.ShopId, 0);
            if (count < 3)
            {
                selected.Add(MapToDto(entry.Candidate, entry.FinalScore, entry.Reason));
                shopCounts[entry.Candidate.ShopId] = count + 1;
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
                selected.Add(MapToDto(entry.Candidate, entry.FinalScore, entry.Reason));
                if (selected.Count >= limit) break;
            }
        }

        return selected;
    }

    private static (double Score, string Reason) ComputeContentScore(
        CatalogProductAnchorProjection anchor,
        ExtractedProductFeatures anchorFeatures,
        CatalogCandidateProjection candidate)
    {
        var score = 0.0;
        var primaryReason = "Gợi ý tương tự";

        if (candidate.CategoryId == anchor.CategoryId)
        {
            score += 36.0;
            primaryReason = "Cùng danh mục";
        }
        else if (anchor.ParentCategoryId.HasValue && candidate.ParentCategoryId == anchor.ParentCategoryId)
        {
            score += 18.0;
            primaryReason = "Danh mục liên quan";
        }

        if (anchor.MinPrice.HasValue && candidate.MinPrice.HasValue)
        {
            var maxP = Math.Max(anchor.MinPrice.Value, candidate.MinPrice.Value);
            if (maxP > 0)
            {
                var diffRatio = (double)Math.Abs(anchor.MinPrice.Value - candidate.MinPrice.Value) / (double)maxP;
                score += 18.0 * Math.Max(0.0, 1.0 - diffRatio);
            }
        }

        var candidateFeatures = TextFeatureExtractor.ExtractProductFeatures(
            candidate.ProductName,
            candidate.Description,
            categoryName: candidate.CategoryName);

        var brandJaccard = TextFeatureExtractor.ComputeJaccard(anchorFeatures.Brands, candidateFeatures.Brands);
        if (brandJaccard > 0)
        {
            score += 12.0 * brandJaccard;
            if (primaryReason == "Gợi ý tương tự")
            {
                primaryReason = "Cùng thương hiệu";
            }
        }

        var attrJaccard = TextFeatureExtractor.ComputeJaccard(anchorFeatures.Attributes, candidateFeatures.Attributes);
        if (attrJaccard > 0)
        {
            score += 10.0 * attrJaccard;
        }

        var nameJaccard = TextFeatureExtractor.ComputeJaccard(anchorFeatures.NameTokens, candidateFeatures.NameTokens);
        score += 14.0 * nameJaccard;

        if (candidate.ShopId == anchor.ShopId)
        {
            score += 8.0;
            if (primaryReason == "Gợi ý tương tự")
            {
                primaryReason = "Cùng gian hàng";
            }
        }

        score += candidate.InStock ? 15.0 : -30.0;

        return (score, primaryReason);
    }

    private static HashSet<string> TokenizeProductName(string text)
    {
        var normalized = RemoveDiacritics(text).ToLowerInvariant();
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return sb.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2 && !VietnameseStopWords.Contains(t))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string RemoveDiacritics(string input)
    {
        var replaced = input.Replace('đ', 'd').Replace('Đ', 'D');
        var normalized = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static RelatedProductItemDto MapToDto(CatalogCandidateProjection c, double score, string reason) => new()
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
        MatchReason = reason,
        Score = score
    };
}
