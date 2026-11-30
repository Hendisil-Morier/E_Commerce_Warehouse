using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.Mappings;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public class CatalogProductService : ICatalogProductService
{
    private readonly IProductRepository _productRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IValidator<PublicProductQueryDto> _queryValidator;
    private readonly ICurrentUser? _currentUser;
    private readonly IPersonalizedRecommendationService? _personalizedRecommendationService;

    public CatalogProductService(
        IProductRepository productRepository,
        ICategoryRepository categoryRepository,
        IValidator<PublicProductQueryDto> queryValidator,
        ICurrentUser? currentUser = null,
        IPersonalizedRecommendationService? personalizedRecommendationService = null)
    {
        _productRepository = productRepository;
        _categoryRepository = categoryRepository;
        _queryValidator = queryValidator;
        _currentUser = currentUser;
        _personalizedRecommendationService = personalizedRecommendationService;
    }

    public async Task<PagedResult<PublicProductListItemDto>> GetPublicProductsAsync(
        PublicProductQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _queryValidator.ValidateAndThrowAsync(query, cancellationToken);

        IReadOnlyCollection<long>? expandedCategoryIds = null;
        if (query.CategoryId.HasValue)
        {
            expandedCategoryIds = await ResolveActiveDescendantCategoryIdsAsync(query.CategoryId.Value, cancellationToken);
            if (expandedCategoryIds.Count == 0)
            {
                return PagedResult<PublicProductListItemDto>.Create(
                    Array.Empty<PublicProductListItemDto>(),
                    query.NormalizedPage,
                    query.NormalizedPageSize,
                    0);
            }
        }

        var pagedProducts = await _productRepository.GetPublicPagedAsync(query, expandedCategoryIds, cancellationToken);
        var variantIds = pagedProducts.Items
            .SelectMany(p => p.Variants.Where(v => v.IsActive).Select(v => v.VariantId))
            .Distinct()
            .ToList();

        var availabilityMap = variantIds.Count == 0
            ? new Dictionary<long, int>()
            : await _productRepository.GetVariantAvailabilityByIdsAsync(variantIds, cancellationToken);

        var items = pagedProducts.Items
            .Select(p => p.ToPublicListItemDto(availabilityMap))
            .ToList();

        // Personalized Search Ranking: áp dụng khi sort="personalized" (hoặc "relevance"),
        // luôn giữ nguyên tập kết quả khớp bộ lọc/từ khóa, chỉ tái xếp hạng theo sở thích người dùng.
        var normalizedSort = query.Sort?.Trim().ToLowerInvariant();
        if (_personalizedRecommendationService is not null &&
            (normalizedSort is "personalized" or "relevance") &&
            items.Count > 1)
        {
            var userId = _currentUser is { IsAuthenticated: true } ? _currentUser.UserId : null;
            var recentIds = ParseRecentIds(query.RecentProductIds);
            var ranked = await _personalizedRecommendationService.RankPublicSearchItemsAsync(
                items,
                query.Q,
                userId,
                query.SessionId,
                recentIds,
                cancellationToken);
            items = ranked.ToList();
        }

        return PagedResult<PublicProductListItemDto>.Create(
            items,
            pagedProducts.Page,
            pagedProducts.PageSize,
            pagedProducts.TotalItems);
    }

    public async Task<PublicProductDetailDto> GetPublicProductByIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        var product = await _productRepository.GetPublicByIdWithDetailsAsync(productId, cancellationToken)
            ?? throw new NotFoundException("Product", productId);

        var activeVariantIds = product.Variants
            .Where(v => v.IsActive)
            .Select(v => v.VariantId)
            .Distinct()
            .ToList();

        var availabilityMap = activeVariantIds.Count == 0
            ? new Dictionary<long, int>()
            : await _productRepository.GetVariantAvailabilityByIdsAsync(activeVariantIds, cancellationToken);

        return product.ToPublicDetailDto(availabilityMap);
    }

    private async Task<IReadOnlyCollection<long>> ResolveActiveDescendantCategoryIdsAsync(
        long rootCategoryId,
        CancellationToken cancellationToken)
    {
        var activeCategories = await _categoryRepository.GetActiveAsNoTrackingAsync(cancellationToken);
        if (!activeCategories.Any(c => c.CategoryId == rootCategoryId))
        {
            return Array.Empty<long>();
        }

        var childrenByParent = activeCategories
            .Where(c => c.ParentCategoryId.HasValue)
            .ToLookup(c => c.ParentCategoryId!.Value, c => c.CategoryId);

        var result = new HashSet<long> { rootCategoryId };
        var queue = new Queue<long>();
        queue.Enqueue(rootCategoryId);

        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            foreach (var childId in childrenByParent[currentId])
            {
                if (result.Add(childId))
                {
                    queue.Enqueue(childId);
                }
            }
        }

        return result;
    }

    private static List<long> ParseRecentIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<long>();
        var ids = new List<long>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, out var id) && id > 0)
            {
                ids.Add(id);
                if (ids.Count >= 20) break;
            }
        }
        return ids;
    }
}

