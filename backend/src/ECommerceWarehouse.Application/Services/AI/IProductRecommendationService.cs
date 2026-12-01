using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IProductRecommendationService
{
    Task<IReadOnlyList<RelatedProductItemDto>> GetRelatedProductsAsync(
        long productId,
        int limit = 8,
        CancellationToken cancellationToken = default);
}
