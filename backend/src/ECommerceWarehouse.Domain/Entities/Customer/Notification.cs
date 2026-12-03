using ECommerceWarehouse.Domain.Entities.Identity;

namespace ECommerceWarehouse.Domain.Entities.Customer;

/// <summary>
/// Thông báo trong ứng dụng cho người dùng (khách hàng, người bán, kho, quản trị).
/// </summary>
public class Notification
{
    public long NotificationId { get; set; }
    public long UserId { get; set; }
    public string Type { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string Message { get; set; } = null!;
    public string? LinkUrl { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }

    public User User { get; set; } = null!;
}
