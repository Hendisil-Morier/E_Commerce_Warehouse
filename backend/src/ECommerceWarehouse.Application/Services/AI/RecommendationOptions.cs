namespace ECommerceWarehouse.Application.Services.AI;

/// <summary>
/// Cấu hình trọng số hành vi, chu kỳ bán rã Time Decay, trọng số Hybrid Ranking,
/// giới hạn đa dạng (Diversity Cap) và TTL Cache — đọc từ appsettings.json mục "Recommendation".
/// </summary>
public sealed class RecommendationOptions
{
    public const string SectionName = "Recommendation";

    // Trọng số tín hiệu hành vi (khởi tạo theo đặc tả, có thể điều chỉnh qua cấu hình)
    public double AddToCartWeight { get; set; } = 5.0;
    public double ActiveCartBoostWeight { get; set; } = 6.0;
    public double PurchaseWeight { get; set; } = 4.0;
    public double WishlistWeight { get; set; } = 3.0;
    public double PositiveReviewWeight { get; set; } = 2.5;
    public double SearchWeight { get; set; } = 2.0;
    public double ProductViewWeight { get; set; } = 1.5;
    public double ClickRecommendationWeight { get; set; } = 2.0;
    public double NegativeReviewPenalty { get; set; } = -3.0;

    // Half-life (ngày) cho Time Decay: Score(t) = Weight * 2^(-t / H)
    public double ProductViewHalfLifeDays { get; set; } = 3.0;
    public double SearchHalfLifeDays { get; set; } = 5.0;
    public double AddToCartHalfLifeDays { get; set; } = 7.0;
    public double WishlistHalfLifeDays { get; set; } = 30.0;
    public double PurchaseHalfLifeDays { get; set; } = 90.0;
    public double ReviewHalfLifeDays { get; set; } = 180.0;

    // Trọng số chuẩn hóa (0..1) của Hybrid Ranking Engine (tổng = 1.0)
    public double CategoryAffinityRankWeight { get; set; } = 0.24;
    public double BrandAndAttributeRankWeight { get; set; } = 0.14;
    public double PriceFitRankWeight { get; set; } = 0.12;
    public double ContentSimilarityRankWeight { get; set; } = 0.12;
    public double CoOccurrenceRankWeight { get; set; } = 0.16;
    public double BehaviorAffinityRankWeight { get; set; } = 0.08;
    public double ReviewQualityRankWeight { get; set; } = 0.06;
    public double PopularityRankWeight { get; set; } = 0.05;
    public double FlashSaleRankWeight { get; set; } = 0.03;

    // Phạt sản phẩm mới mua gần đây (trừ điểm 0..1) & Diversity Cap
    public int RecentlyPurchasedWindowDays { get; set; } = 14;
    public double RecentlyPurchasedPenalty { get; set; } = 0.25;
    public int MaxProductsPerShop { get; set; } = 2;
    public int MaxProductsPerCategory { get; set; } = 4;

    // Cache TTL & Limits
    public int ProfileCacheMinutes { get; set; } = 10;
    public int RecommendationCacheMinutes { get; set; } = 10;
    public int PopularFallbackCacheMinutes { get; set; } = 15;
    public int MaxRecentProductIdsFromClient { get; set; } = 20;
    public int GuestSessionMergeWindowDays { get; set; } = 7;
    public int ViewDeduplicationSeconds { get; set; } = 60;
}
