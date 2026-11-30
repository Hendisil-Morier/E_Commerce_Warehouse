namespace ECommerceWarehouse.Application.DTOs.AI;

public sealed class StorefrontChatRequestDto
{
    public string Message { get; set; } = string.Empty;
    public List<ChatHistoryTurnDto>? History { get; set; }
    public List<long>? LastRecommendedProductIds { get; set; }
    public string? SessionId { get; set; }
    public List<long>? RecentProductIds { get; set; }
}

public sealed class ChatHistoryTurnDto
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

public sealed class ChatProductCardDto
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? PrimaryImageUrl { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public bool InStock { get; set; }
    public int AvailableQuantity { get; set; }
    public string? MatchReason { get; set; }
}

public sealed class StorefrontChatResponseDto
{
    public string Reply { get; set; } = string.Empty;
    public string Intent { get; set; } = "SearchProduct";
    public List<ChatProductCardDto> Products { get; set; } = new();
    public List<string> QuickReplies { get; set; } = new();
    public bool UsedFallback { get; set; }
    public bool IsPersonalized { get; set; }
}
