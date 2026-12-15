using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Chat;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Chat;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.Application.Services;

public interface IChatService
{
    Task<ChatConversationDto> StartOrGetConversationAsync(long shopId, CancellationToken cancellationToken = default);
    Task<List<ChatConversationDto>> GetMyConversationsAsync(string mode = "customer", CancellationToken cancellationToken = default);
    Task<List<ChatMessageDto>> GetMessagesAsync(long conversationId, CancellationToken cancellationToken = default);
    Task<ChatMessageDto> SendMessageAsync(long conversationId, string content, CancellationToken cancellationToken = default);
    Task<bool> CanUserAccessConversationAsync(long conversationId, long userId, CancellationToken cancellationToken = default);
}

public class ChatService : IChatService
{
    private readonly IChatRepository _repo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;

    public ChatService(IChatRepository repo, IUnitOfWork unitOfWork, ICurrentUser currentUser)
    {
        _repo = repo;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public async Task<ChatConversationDto> StartOrGetConversationAsync(long shopId, CancellationToken cancellationToken = default)
    {
        var customerId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        if (shopId <= 0 || !await _repo.ShopExistsAndActiveAsync(shopId, cancellationToken))
        {
            throw new NotFoundException("Shop", shopId);
        }

        var existing = await _repo.GetConversationAsync(customerId, shopId, cancellationToken);
        if (existing != null)
        {
            return await _repo.GetConversationDtoAsync(existing.ConversationId, customerId, cancellationToken)
                ?? throw new NotFoundException("ChatConversation", existing.ConversationId);
        }

        var now = DateTime.UtcNow;
        var created = new ChatConversation
        {
            CustomerId = customerId,
            ShopId = shopId,
            LastMessageAt = now,
            CreatedAt = now
        };
        await _repo.AddConversationAsync(created, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return await _repo.GetConversationDtoAsync(created.ConversationId, customerId, cancellationToken)
            ?? throw new NotFoundException("ChatConversation", created.ConversationId);
    }

    public async Task<List<ChatConversationDto>> GetMyConversationsAsync(string mode = "customer", CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        if (string.Equals(mode, "seller", StringComparison.OrdinalIgnoreCase))
        {
            if (!_currentUser.IsInRole(RoleNames.Seller))
            {
                throw new BusinessException(ErrorCodes.Forbidden, "Tài khoản không có quyền Nhà bán để truy cập hội thoại Shop.", 403);
            }
            var sellerId = await _currentUser.GetSellerIdAsync(cancellationToken)
                ?? throw new BusinessException(ErrorCodes.Forbidden, "Tài khoản không có hồ sơ Nhà bán hợp lệ.", 403);
            return await _repo.GetSellerConversationsAsync(sellerId, cancellationToken);
        }

        return await _repo.GetCustomerConversationsAsync(userId, cancellationToken);
    }

    public async Task<List<ChatMessageDto>> GetMessagesAsync(long conversationId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var (_, _) = await RequireParticipantAsync(conversationId, userId, cancellationToken);

        await _repo.MarkOtherMessagesAsReadAsync(conversationId, userId, cancellationToken);
        return await _repo.GetMessagesAsync(conversationId, 100, cancellationToken);
    }

    public async Task<ChatMessageDto> SendMessageAsync(long conversationId, string content, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var trimmed = content?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 2000)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Nội dung tin nhắn phải từ 1 đến 2000 ký tự.", 400);
        }

        var (conv, senderRole) = await RequireParticipantAsync(conversationId, userId, cancellationToken);
        var now = DateTime.UtcNow;

        var msg = new ChatMessage
        {
            ConversationId = conv.ConversationId,
            SenderUserId = userId,
            SenderRole = senderRole,
            Content = trimmed,
            IsRead = false,
            CreatedAt = now
        };

        conv.LastMessageAt = now;
        conv.LastMessagePreview = trimmed.Length > 140 ? trimmed[..140] + "…" : trimmed;

        await _repo.AddMessageAsync(msg, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var senderName = senderRole == "Seller"
            ? conv.Shop.ShopName
            : (conv.Customer.FullName ?? conv.Customer.Username ?? $"Khách #{userId}");

        return new ChatMessageDto
        {
            MessageId = msg.MessageId,
            ConversationId = msg.ConversationId,
            SenderUserId = msg.SenderUserId,
            SenderName = senderName,
            SenderRole = msg.SenderRole,
            Content = msg.Content,
            IsRead = msg.IsRead,
            CreatedAt = msg.CreatedAt
        };
    }

    public async Task<bool> CanUserAccessConversationAsync(long conversationId, long userId, CancellationToken cancellationToken = default)
    {
        var conv = await _repo.GetConversationByIdWithParticipantsAsync(conversationId, cancellationToken);
        if (conv == null) return false;
        if (conv.CustomerId == userId)
        {
            return conv.Customer == null || conv.Customer.IsActive;
        }
        if (conv.Shop.Seller.UserId == userId)
        {
            var sellerUserActive = conv.Shop.Seller.User == null || conv.Shop.Seller.User.IsActive;
            return sellerUserActive && conv.Shop.Seller.Status == SellerStatus.Approved;
        }
        return false;
    }

    private async Task<(ChatConversation Conv, string SenderRole)> RequireParticipantAsync(
        long conversationId,
        long userId,
        CancellationToken cancellationToken)
    {
        var conv = await _repo.GetConversationByIdWithParticipantsAsync(conversationId, cancellationToken)
            ?? throw new NotFoundException("ChatConversation", conversationId);

        if (conv.CustomerId == userId)
        {
            if (conv.Customer != null && !conv.Customer.IsActive)
            {
                throw new BusinessException(ErrorCodes.AccountLocked, "Tài khoản của bạn đã bị khóa.", 403);
            }
            return (conv, "Customer");
        }

        if (conv.Shop.Seller.UserId == userId)
        {
            if ((conv.Shop.Seller.User != null && !conv.Shop.Seller.User.IsActive) ||
                conv.Shop.Seller.Status != SellerStatus.Approved)
            {
                throw new BusinessException(ErrorCodes.Forbidden, "Hồ sơ Nhà bán hiện không còn hoạt động để nhắn tin.", 403);
            }
            return (conv, "Seller");
        }

        throw new BusinessException(ErrorCodes.Forbidden, "Bạn không phải thành viên của cuộc hội thoại này.", 403);
    }
}
