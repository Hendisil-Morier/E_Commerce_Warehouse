using ECommerceWarehouse.Application.DTOs.Common;

namespace ECommerceWarehouse.Application.DTOs.Customer;

public class NotificationQueryDto : PaginationQuery
{
    public bool? UnreadOnly { get; set; }
}

public class NotificationDto
{
    public long NotificationId { get; set; }
    public string Type { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string Message { get; set; } = null!;
    public string? LinkUrl { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class NotificationUnreadCountDto
{
    public int UnreadCount { get; set; }
}
