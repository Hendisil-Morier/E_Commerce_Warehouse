using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IAdminProductModerationAiService
{
    Task<ProductModerationAiResultDto> CheckProductAsync(
        long productId,
        AdminProductModerationRequestDto? request = null,
        CancellationToken cancellationToken = default);
}
