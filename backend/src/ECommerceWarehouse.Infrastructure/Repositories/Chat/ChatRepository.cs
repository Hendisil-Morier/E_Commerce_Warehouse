using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Chat;
using ECommerceWarehouse.Domain.Entities.Chat;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class ChatRepository : IChatRepository
{
    private readonly ApplicationDbContext _context;

    public ChatRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public Task<bool> ShopExistsAndActiveAsync(long shopId, CancellationToken cancellationToken = default)
        => _context.Shops.AsNoTracking().AnyAsync(s => s.ShopId == shopId && s.IsActive, cancellationToken);

    public Task<ChatConversation?> GetConversationAsync(long customerId, long shopId, CancellationToken cancellationToken = default)
        => _context.ChatConversations.FirstOrDefaultAsync(c => c.CustomerId == customerId && c.ShopId == shopId, cancellationToken);

    public Task<ChatConversation?> GetConversationByIdWithParticipantsAsync(long conversationId, CancellationToken cancellationToken = default)
        => _context.ChatConversations
            .Include(c => c.Customer)
            .Include(c => c.Shop)
                .ThenInclude(s => s.Seller)
                    .ThenInclude(sel => sel.User)
            .FirstOrDefaultAsync(c => c.ConversationId == conversationId, cancellationToken);

    public Task<List<ChatConversationDto>> GetCustomerConversationsAsync(long customerId, CancellationToken cancellationToken = default)
        => _context.ChatConversations
            .AsNoTracking()
            .Where(c => c.CustomerId == customerId)
            .OrderByDescending(c => c.LastMessageAt)
            .Select(c => new ChatConversationDto
            {
                ConversationId = c.ConversationId,
                CustomerId = c.CustomerId,
                CustomerName = c.Customer.FullName ?? c.Customer.Username ?? $"Khách #{c.CustomerId}",
                ShopId = c.ShopId,
                ShopName = c.Shop.ShopName,
                ShopLogoUrl = c.Shop.LogoUrl,
                LastMessagePreview = c.LastMessagePreview,
                LastMessageAt = c.LastMessageAt,
                UnreadCount = c.Messages.Count(m => !m.IsRead && m.SenderUserId != customerId)
            })
            .ToListAsync(cancellationToken);

    public Task<List<ChatConversationDto>> GetSellerConversationsAsync(long sellerId, CancellationToken cancellationToken = default)
        => _context.ChatConversations
            .AsNoTracking()
            .Where(c => c.Shop.SellerId == sellerId)
            .OrderByDescending(c => c.LastMessageAt)
            .Select(c => new ChatConversationDto
            {
                ConversationId = c.ConversationId,
                CustomerId = c.CustomerId,
                CustomerName = c.Customer.FullName ?? c.Customer.Username ?? $"Khách #{c.CustomerId}",
                ShopId = c.ShopId,
                ShopName = c.Shop.ShopName,
                ShopLogoUrl = c.Shop.LogoUrl,
                LastMessagePreview = c.LastMessagePreview,
                LastMessageAt = c.LastMessageAt,
                UnreadCount = c.Messages.Count(m => !m.IsRead && m.SenderRole == "Customer")
            })
            .ToListAsync(cancellationToken);

    public Task<ChatConversationDto?> GetConversationDtoAsync(long conversationId, long viewerUserId, CancellationToken cancellationToken = default)
        => _context.ChatConversations
            .AsNoTracking()
            .Where(c => c.ConversationId == conversationId)
            .Select(c => new ChatConversationDto
            {
                ConversationId = c.ConversationId,
                CustomerId = c.CustomerId,
                CustomerName = c.Customer.FullName ?? c.Customer.Username ?? $"Khách #{c.CustomerId}",
                ShopId = c.ShopId,
                ShopName = c.Shop.ShopName,
                ShopLogoUrl = c.Shop.LogoUrl,
                LastMessagePreview = c.LastMessagePreview,
                LastMessageAt = c.LastMessageAt,
                UnreadCount = c.Messages.Count(m => !m.IsRead && m.SenderUserId != viewerUserId)
            })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<ChatMessageDto>> GetMessagesAsync(long conversationId, int take = 100, CancellationToken cancellationToken = default)
    {
        var items = await _context.ChatMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.MessageId)
            .Take(take)
            .Select(m => new ChatMessageDto
            {
                MessageId = m.MessageId,
                ConversationId = m.ConversationId,
                SenderUserId = m.SenderUserId,
                SenderName = m.SenderRole == "Seller"
                    ? m.Conversation.Shop.ShopName
                    : (m.SenderUser.FullName ?? m.SenderUser.Username ?? $"Khách #{m.SenderUserId}"),
                SenderRole = m.SenderRole,
                Content = m.Content,
                IsRead = m.IsRead,
                CreatedAt = m.CreatedAt
            })
            .ToListAsync(cancellationToken);

        items.Reverse();
        return items;
    }

    public async Task AddConversationAsync(ChatConversation conversation, CancellationToken cancellationToken = default)
        => await _context.ChatConversations.AddAsync(conversation, cancellationToken);

    public async Task AddMessageAsync(ChatMessage message, CancellationToken cancellationToken = default)
        => await _context.ChatMessages.AddAsync(message, cancellationToken);

    public async Task MarkOtherMessagesAsReadAsync(long conversationId, long readerUserId, CancellationToken cancellationToken = default)
    {
        await _context.ChatMessages
            .Where(m => m.ConversationId == conversationId && m.SenderUserId != readerUserId && !m.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true), cancellationToken);
    }
}
