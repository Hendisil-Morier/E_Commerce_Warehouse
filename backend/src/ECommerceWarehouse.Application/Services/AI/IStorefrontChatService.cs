using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IStorefrontChatService
{
    Task<StorefrontChatResponseDto> HandleChatAsync(
        StorefrontChatRequestDto request,
        CancellationToken cancellationToken = default);
}
