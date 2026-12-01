namespace ECommerceWarehouse.Application.DTOs.Chat;

public class ChatConversationDto
{
    public long ConversationId { get; set; }
    public long CustomerId { get; set; }
    public string CustomerName { get; set; } = null!;
    public long ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public string? ShopLogoUrl { get; set; }
    public string? LastMessagePreview { get; set; }
    public DateTime LastMessageAt { get; set; }
    public int UnreadCount { get; set; }
}

public class ChatMessageDto
{
    public long MessageId { get; set; }
    public long ConversationId { get; set; }
    public long SenderUserId { get; set; }
    public string SenderName { get; set; } = null!;
    public string SenderRole { get; set; } = null!; // Customer, Seller
    public string Content { get; set; } = null!;
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class StartConversationRequestDto
{
    public long ShopId { get; set; }
}

public class SendChatMessageRequestDto
{
    public string Content { get; set; } = null!;
}
