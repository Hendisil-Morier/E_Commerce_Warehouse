using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Identity;

namespace ECommerceWarehouse.Domain.Entities.Customer;

/// <summary>
/// Nhật ký hành vi người dùng (đã đăng nhập hoặc khách vãng lai qua SessionId)
/// phục vụ xây dựng User Taste Profile, Recently Viewed và Recommendation Analytics.
/// </summary>
public class UserBehaviorEvent
{
    public long EventId { get; set; }
    public long? UserId { get; set; }
    public string SessionId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public long? ProductId { get; set; }
    public long? CategoryId { get; set; }
    public string? SearchQuery { get; set; }
    public string? RecommendationSource { get; set; }
    public string? MetadataJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User? User { get; set; }
    public Product? Product { get; set; }
    public Category? Category { get; set; }
}
