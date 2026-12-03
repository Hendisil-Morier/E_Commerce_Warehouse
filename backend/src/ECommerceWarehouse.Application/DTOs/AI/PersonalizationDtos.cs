namespace ECommerceWarehouse.Application.DTOs.AI;

public sealed class PriceRangeDto
{
    public decimal Min { get; set; }
    public decimal Max { get; set; }
    public decimal Median { get; set; }
}

public sealed class UserTasteProfileDto
{
    public long? UserId { get; set; }
    public string? SessionId { get; set; }
    public bool IsColdStart { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
    public Dictionary<long, double> PreferredCategories { get; set; } = new();
    public Dictionary<long, double> PreferredParentCategories { get; set; } = new();
    public Dictionary<long, string> CategoryNames { get; set; } = new();
    public Dictionary<string, double> PreferredBrands { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<long, double> PreferredShops { get; set; } = new();
    public Dictionary<long, double> NegativeShops { get; set; } = new();
    public PriceRangeDto? PreferredPriceRange { get; set; }
    public Dictionary<string, double> PreferredKeywords { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, double> PreferredAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<long> PositiveProductIds { get; set; } = new();
    public HashSet<long> NegativeProductIds { get; set; } = new();
    public HashSet<long> RecentlyPurchasedProductIds { get; set; } = new();
    public Dictionary<long, int> FrequentlyPurchasedCategories { get; set; } = new();
    public List<long> RecentlyViewedProducts { get; set; } = new();
    public List<long> CartProductIds { get; set; } = new();
    public List<string> CartProductNames { get; set; } = new();
    public List<long> WishlistProductIds { get; set; } = new();
    public List<string> WishlistProductNames { get; set; } = new();
    public List<string> RecentSearchQueries { get; set; } = new();
    public int TotalValidPurchases { get; set; }
}

public sealed class PersonalizedRecommendationItemDto
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public long ShopId { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string? PrimaryImageUrl { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public bool InStock { get; set; }
    public int TotalAvailableQuantity { get; set; }
    public double AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public bool HasActiveFlashSale { get; set; }
    public decimal? FlashSalePrice { get; set; }
    public string MatchReason { get; set; } = string.Empty;
    public string RecommendationSource { get; set; } = string.Empty;
    public double Score { get; set; }
    public double? Confidence { get; set; }
    public double? Lift { get; set; }
}

public sealed class ForYouRecommendationsResponseDto
{
    public bool IsPersonalized { get; set; }
    public bool IsColdStart { get; set; }
    public string Strategy { get; set; } = "popular_fallback";
    public List<string> TopInterestCategories { get; set; } = new();
    public List<PersonalizedRecommendationItemDto> Items { get; set; } = new();
}

public sealed class RecentlyViewedResponseDto
{
    public List<PersonalizedRecommendationItemDto> Items { get; set; } = new();
}

public sealed class FrequentlyBoughtTogetherResponseDto
{
    public long AnchorProductId { get; set; }
    public List<PersonalizedRecommendationItemDto> Items { get; set; } = new();
}

public sealed class SmartCartSuggestionsResponseDto
{
    public int CartItemCount { get; set; }
    public List<PersonalizedRecommendationItemDto> Items { get; set; } = new();
}

public sealed class TrackBehaviorEventRequestDto
{
    public string SessionId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public long? ProductId { get; set; }
    public long? CategoryId { get; set; }
    public string? SearchQuery { get; set; }
    public string? RecommendationSource { get; set; }
    public string? MetadataJson { get; set; }
}

public sealed class TrackBehaviorEventResponseDto
{
    public bool Recorded { get; set; }
    public bool Deduplicated { get; set; }
    public string EventType { get; set; } = string.Empty;
}

public sealed class MergeGuestSessionRequestDto
{
    public string SessionId { get; set; } = string.Empty;
    public List<long>? RecentProductIds { get; set; }
}

public sealed class MergeGuestSessionResponseDto
{
    public int MergedEventCount { get; set; }
}

public sealed class PersonalizedPromotionItemDto
{
    public string PromotionType { get; set; } = string.Empty;
    public long ReferenceId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Code { get; set; }
    public long? ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? CategoryName { get; set; }
    public string? ShopName { get; set; }
    public decimal? OriginalPrice { get; set; }
    public decimal? DiscountedPrice { get; set; }
    public decimal? MinOrderAmount { get; set; }
    public DateTime EndTime { get; set; }
    public string? ImageUrl { get; set; }
    public string MatchReason { get; set; } = string.Empty;
    public double Score { get; set; }
}

public sealed class PersonalizedPromotionsResponseDto
{
    public bool IsPersonalized { get; set; }
    public List<PersonalizedPromotionItemDto> Items { get; set; } = new();
}

public sealed class RecommendationSourceMetricDto
{
    public string Source { get; set; } = string.Empty;
    public int Impressions { get; set; }
    public int Clicks { get; set; }
    public int AddToCarts { get; set; }
    public int Purchases { get; set; }
    public double ClickThroughRatePercent { get; set; }
    public double CartConversionRatePercent { get; set; }
}

public sealed class RecommendationAnalyticsSummaryDto
{
    public int LookbackDays { get; set; }
    public int TotalImpressions { get; set; }
    public int TotalClicks { get; set; }
    public int TotalAddToCarts { get; set; }
    public int TotalPurchases { get; set; }
    public double OverallCtrPercent { get; set; }
    public List<RecommendationSourceMetricDto> BySource { get; set; } = new();
}

public sealed class CustomerIntelligenceItemDto
{
    public long UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Segment { get; set; } = string.Empty;
    public int ValidOrderCount { get; set; }
    public decimal TotalSpent { get; set; }
    public DateTime? LastOrderAt { get; set; }
    public int? DaysSinceLastOrder { get; set; }
    public double ChurnRiskScore { get; set; }
    public string ChurnRiskLevel { get; set; } = "Low";
    public string? PredictedNextCategory { get; set; }
    public int? EstimatedNextPurchaseDays { get; set; }
    public string PredictionNote { get; set; } = string.Empty;
}

public sealed class CustomerIntelligenceOverviewDto
{
    public int TotalEvaluatedCustomers { get; set; }
    public Dictionary<string, int> SegmentCounts { get; set; } = new();
    public int HighChurnRiskCount { get; set; }
    public List<CustomerIntelligenceItemDto> Customers { get; set; } = new();
}
