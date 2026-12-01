using ECommerceWarehouse.Application.DTOs.Chat;
using ECommerceWarehouse.Domain.Entities.Chat;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

public interface IChatRepository
{
    Task<bool> ShopExistsAndActiveAsync(long shopId, CancellationToken cancellationToken = default);
    Task<ChatConversation?> GetConversationAsync(long customerId, long shopId, CancellationToken cancellationToken = default);
    Task<ChatConversation?> GetConversationByIdWithParticipantsAsync(long conversationId, CancellationToken cancellationToken = default);
    Task<List<ChatConversationDto>> GetCustomerConversationsAsync(long customerId, CancellationToken cancellationToken = default);
    Task<List<ChatConversationDto>> GetSellerConversationsAsync(long sellerId, CancellationToken cancellationToken = default);
    Task<ChatConversationDto?> GetConversationDtoAsync(long conversationId, long viewerUserId, CancellationToken cancellationToken = default);
    Task<List<ChatMessageDto>> GetMessagesAsync(long conversationId, int take = 100, CancellationToken cancellationToken = default);
    Task AddConversationAsync(ChatConversation conversation, CancellationToken cancellationToken = default);
    Task AddMessageAsync(ChatMessage message, CancellationToken cancellationToken = default);
    Task MarkOtherMessagesAsReadAsync(long conversationId, long readerUserId, CancellationToken cancellationToken = default);
}
