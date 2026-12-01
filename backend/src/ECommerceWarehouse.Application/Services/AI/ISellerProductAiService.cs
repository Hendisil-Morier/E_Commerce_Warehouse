using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

public interface ISellerProductAiService
{
    Task<SellerProductAssistResponseDto> GenerateProductAssistAsync(
        SellerProductAssistRequestDto request,
        CancellationToken cancellationToken = default);
}
