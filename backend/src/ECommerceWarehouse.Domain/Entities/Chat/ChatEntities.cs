using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Entities.Seller;

namespace ECommerceWarehouse.Domain.Entities.Chat;

public class ChatConversation
{
    public long ConversationId { get; set; }
    public long CustomerId { get; set; }
    public long ShopId { get; set; }
    public string? LastMessagePreview { get; set; }
    public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User Customer { get; set; } = null!;
    public Shop Shop { get; set; } = null!;
    public ICollection<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
}

public class ChatMessage
{
    public long MessageId { get; set; }
    public long ConversationId { get; set; }
    public long SenderUserId { get; set; }
    public string SenderRole { get; set; } = "Customer"; // Customer, Seller
    public string Content { get; set; } = null!;
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ChatConversation Conversation { get; set; } = null!;
    public User SenderUser { get; set; } = null!;
}
