namespace ECommerceWarehouse.Application.Contracts.Persistence;

/// <summary>
/// Repository truy vấn đọc (Read-only) chuyên phục vụ Chatbot Storefront (Pha 4)
/// và Gợi ý sản phẩm liên quan 0-token (Pha 5).
/// </summary>
public interface IAiCatalogQueryRepository
{
    Task<IReadOnlyList<CatalogCandidateProjection>> SearchActiveProductsAsync(
        CatalogSearchCriteria criteria,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CatalogCandidateProjection>> GetActiveProductsByIdsAsync(
        IReadOnlyCollection<long> productIds,
        CancellationToken cancellationToken = default);

    Task<CatalogProductAnchorProjection?> GetActiveProductAnchorAsync(
        long productId,
        CancellationToken cancellationToken = default);

    Task<CoOccurrenceStatsProjection> GetProductCoOccurrenceAsync(
        long productId,
        int lookbackDays = 180,
        int maxNeighbors = 25,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CatalogCandidateProjection>> GetContentRelatedCandidatesAsync(
        long excludeProductId,
        long categoryId,
        long? parentCategoryId,
        long shopId,
        int maxCandidates = 60,
        CancellationToken cancellationToken = default);
}

public sealed record CatalogSearchCriteria
{
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    public IReadOnlyCollection<long>? CategoryIds { get; init; }
    public decimal? MinPrice { get; init; }
    public decimal? MaxPrice { get; init; }
    public bool InStockOnly { get; init; }
    /// <summary>
    /// relevance | price_asc | price_desc | newest
    /// </summary>
    public string SortBy { get; init; } = "relevance";
    public bool MatchAnyKeyword { get; init; }
    public int Limit { get; init; } = 6;
}

public sealed record CatalogCandidateProjection(
    long ProductId,
    string ProductName,
    string? Description,
    long ShopId,
    string ShopName,
    long CategoryId,
    long? ParentCategoryId,
    string CategoryName,
    string? PrimaryImageUrl,
    decimal? MinPrice,
    decimal? MaxPrice,
    int TotalAvailableQuantity,
    DateTime CreatedAt)
{
    public bool InStock => TotalAvailableQuantity > 0;
}

public sealed record CatalogProductAnchorProjection(
    long ProductId,
    string ProductName,
    long ShopId,
    long CategoryId,
    long? ParentCategoryId,
    decimal? MinPrice,
    decimal? MaxPrice);

public sealed record CoOccurrenceStatsProjection(
    int AnchorOrderCount,
    IReadOnlyDictionary<long, int> CoOrderCountsByProductId,
    IReadOnlyDictionary<long, int> TotalOrderCountsByProductId);
