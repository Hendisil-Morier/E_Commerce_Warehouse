using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Domain.Entities.Customer;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

public interface INotificationRepository
{
    Task AddAsync(Notification notification, CancellationToken cancellationToken = default);
    Task AddRangeAsync(IEnumerable<Notification> notifications, CancellationToken cancellationToken = default);
    Task<PagedResult<NotificationDto>> GetPagedByUserAsync(long userId, NotificationQueryDto query, CancellationToken cancellationToken = default);
    Task<int> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default);
    Task<Notification?> GetByIdAsync(long notificationId, CancellationToken cancellationToken = default);
    Task<int> MarkAllAsReadAsync(long userId, CancellationToken cancellationToken = default);
    Task<List<long>> GetActiveUserIdsByRolesAsync(IReadOnlyCollection<string> roleNames, CancellationToken cancellationToken = default);
    Task<string?> GetUserEmailByIdAsync(long userId, CancellationToken cancellationToken = default);
}
