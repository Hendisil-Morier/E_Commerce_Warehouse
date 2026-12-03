using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories.Customer;

public class NotificationRepository : INotificationRepository
{
    private readonly ApplicationDbContext _context;

    public NotificationRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public Task AddAsync(Notification notification, CancellationToken cancellationToken = default)
        => _context.Notifications.AddAsync(notification, cancellationToken).AsTask();

    public Task AddRangeAsync(IEnumerable<Notification> notifications, CancellationToken cancellationToken = default)
        => _context.Notifications.AddRangeAsync(notifications, cancellationToken);

    public async Task<PagedResult<NotificationDto>> GetPagedByUserAsync(
        long userId,
        NotificationQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var baseQuery = _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (query.UnreadOnly == true)
        {
            baseQuery = baseQuery.Where(n => !n.IsRead);
        }

        var projected = baseQuery
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.NotificationId)
            .Select(n => new NotificationDto
            {
                NotificationId = n.NotificationId,
                Type = n.Type,
                Title = n.Title,
                Message = n.Message,
                LinkUrl = n.LinkUrl,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt
            });

        return await projected.ToPagedResultAsync(query, cancellationToken);
    }

    public Task<int> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default)
        => _context.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

    public Task<Notification?> GetByIdAsync(long notificationId, CancellationToken cancellationToken = default)
        => _context.Notifications.FirstOrDefaultAsync(n => n.NotificationId == notificationId, cancellationToken);

    public Task<int> MarkAllAsReadAsync(long userId, CancellationToken cancellationToken = default)
        => _context.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), cancellationToken);

    public Task<List<long>> GetActiveUserIdsByRolesAsync(
        IReadOnlyCollection<string> roleNames,
        CancellationToken cancellationToken = default)
        => _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.UserRoles.Any(ur => roleNames.Contains(ur.Role.RoleName)))
            .Select(u => u.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public Task<string?> GetUserEmailByIdAsync(long userId, CancellationToken cancellationToken = default)
        => _context.Users
            .AsNoTracking()
            .Where(u => u.UserId == userId && u.IsActive)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
}
