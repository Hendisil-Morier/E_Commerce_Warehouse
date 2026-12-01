using ECommerceWarehouse.Domain.Entities.Customer;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

/// <summary>
/// Repository đọc/ghi chuyên dụng cho hệ thống AI cá nhân hóa:
/// - Truy vấn tín hiệu hành vi thật của từng người dùng (Orders, Cart, Wishlist, Reviews, UserBehaviorEvents).
/// - Truy vấn tập ứng viên catalog kèm rating, doanh số, flash sale và tên biến thể (không N+1).
/// - Phân tích Association Rules (Support, Confidence, Lift) cho mua kèm và Smart Cart.
/// - Theo dõi sự kiện hành vi, gộp Guest -> User và tổng hợp Recommendation Analytics / Customer Intelligence.
/// </summary>
public interface IPersonalizationRepository
{
    Task<UserSignalsSnapshot> GetUserSignalsAsync(
        long userId,
        int lookbackDays = 180,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserBehaviorSignalRow>> GetSessionBehaviorEventsAsync(
        string sessionId,
        int lookbackDays = 30,
        int maxEvents = 120,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EnrichedCatalogCandidate>> GetActiveCatalogCandidatesAsync(
        IReadOnlyCollection<long>? categoryIds = null,
        IReadOnlyCollection<long>? shopIds = null,
        IReadOnlyCollection<long>? productIds = null,
        bool includeGeneralPool = false,
        int maxCandidates = 160,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EnrichedCatalogCandidate>> GetPopularActiveProductsAsync(
        int limit = 24,
        int lookbackDays = 60,
        CancellationToken cancellationToken = default);

    Task<MultiAnchorCoOccurrenceResult> GetMultiAnchorCoOccurrenceAsync(
        IReadOnlyCollection<long> anchorProductIds,
        int lookbackDays = 180,
        int maxNeighbors = 40,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActivePromotionCandidate>> GetActivePromotionsForPersonalizationAsync(
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<bool> ActiveProductExistsAsync(long productId, CancellationToken cancellationToken = default);
    Task<bool> ActiveCategoryExistsAsync(long categoryId, CancellationToken cancellationToken = default);

    Task<bool> HasRecentDuplicateEventAsync(
        long? userId,
        string sessionId,
        string eventType,
        long? productId,
        string? searchQuery,
        DateTime sinceUtc,
        CancellationToken cancellationToken = default);

    Task AddBehaviorEventAsync(UserBehaviorEvent behaviorEvent, CancellationToken cancellationToken = default);

    Task<int> MergeGuestSessionToUserAsync(
        string sessionId,
        long userId,
        DateTime minCreatedAtUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecommendationAnalyticsRow>> GetRecommendationAnalyticsRowsAsync(
        DateTime fromUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomerIntelligenceRawRow>> GetCustomerIntelligenceRowsAsync(
        int lookbackDays = 365,
        int maxCustomers = 200,
        CancellationToken cancellationToken = default);
}

public sealed record UserSignalsSnapshot(
    IReadOnlyList<UserPurchaseSignalRow> Purchases,
    IReadOnlyList<UserCartSignalRow> CurrentCartItems,
    IReadOnlyList<UserWishlistSignalRow> WishlistItems,
    IReadOnlyList<UserReviewSignalRow> Reviews,
    IReadOnlyList<UserBehaviorSignalRow> BehaviorEvents);

public sealed record UserPurchaseSignalRow(
    long OrderId,
    long ProductId,
    string ProductName,
    string? Description,
    string VariantName,
    long CategoryId,
    long? ParentCategoryId,
    string CategoryName,
    long ShopId,
    string ShopName,
    decimal UnitPrice,
    int Quantity,
    DateTime PurchasedAt);

public sealed record UserCartSignalRow(
    long ProductId,
    long VariantId,
    string ProductName,
    string? Description,
    string VariantName,
    long CategoryId,
    long? ParentCategoryId,
    string CategoryName,
    long ShopId,
    string ShopName,
    decimal UnitPrice,
    int Quantity,
    DateTime AddedAt);

public sealed record UserWishlistSignalRow(
    long ProductId,
    string ProductName,
    string? Description,
    long CategoryId,
    long? ParentCategoryId,
    string CategoryName,
    long ShopId,
    string ShopName,
    decimal? MinPrice,
    DateTime AddedAt);

public sealed record UserReviewSignalRow(
    long ProductId,
    long ShopId,
    long CategoryId,
    long? ParentCategoryId,
    string ProductName,
    sbyte Rating,
    DateTime CreatedAt);

public sealed record UserBehaviorSignalRow(
    long EventId,
    string EventType,
    long? ProductId,
    long? CategoryId,
    string? SearchQuery,
    string? RecommendationSource,
    DateTime CreatedAt);

public sealed record EnrichedCatalogCandidate(
    long ProductId,
    string ProductName,
    string? Description,
    IReadOnlyList<string> VariantNames,
    long ShopId,
    string ShopName,
    long CategoryId,
    long? ParentCategoryId,
    string CategoryName,
    string? PrimaryImageUrl,
    decimal? MinPrice,
    decimal? MaxPrice,
    int TotalAvailableQuantity,
    double AverageRating,
    int ReviewCount,
    int RecentOrderCount,
    bool HasActiveFlashSale,
    decimal? FlashSalePrice,
    DateTime CreatedAt)
{
    public bool InStock => TotalAvailableQuantity > 0;
}

public sealed record AssociationPairStats(
    long ProductId,
    long AnchorProductId,
    int CoOrderCount,
    int AnchorOrderCount,
    int CandidateOrderCount,
    double Support,
    double Confidence,
    double Lift,
    double OchiaiScore);

public sealed record MultiAnchorCoOccurrenceResult(
    int TotalValidOrders,
    IReadOnlyDictionary<long, AssociationPairStats> BestPairByCandidateId);

public sealed record ActivePromotionCandidate(
    string PromotionType, // FlashSale | Voucher
    long ReferenceId,
    string Title,
    string? Code,
    long? ProductId,
    string? ProductName,
    long? CategoryId,
    long? ParentCategoryId,
    string? CategoryName,
    long? ShopId,
    string? ShopName,
    decimal? OriginalPrice,
    decimal? DiscountedPrice,
    decimal? MinOrderAmount,
    DateTime EndTime,
    string? ImageUrl);

public sealed record RecommendationAnalyticsRow(
    string Source,
    string EventType,
    int Count,
    int DistinctUsersOrSessions);

public sealed record CustomerIntelligenceRawRow(
    long UserId,
    string FullName,
    string Email,
    DateTime RegisteredAt,
    int ValidOrderCount,
    decimal TotalSpent,
    DateTime? LastOrderAt,
    DateTime? FirstOrderAt,
    IReadOnlyList<long> PurchasedCategoryIds,
    IReadOnlyList<string> PurchasedCategoryNames,
    IReadOnlyList<DateTime> OrderDates,
    int RecentBehaviorCount);
