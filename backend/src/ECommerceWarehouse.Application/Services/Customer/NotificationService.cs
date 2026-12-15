using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Customer;
using ECommerceWarehouse.Domain.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ECommerceWarehouse.Application.Services;

public interface INotificationService
{
    Task CreateForUserAsync(
        long userId,
        string type,
        string title,
        string message,
        string? linkUrl = null,
        bool sendCustomerEmailIfImportant = false,
        CancellationToken cancellationToken = default);

    Task CreateForRolesAsync(
        IReadOnlyCollection<string> roleNames,
        string type,
        string title,
        string message,
        string? linkUrl = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<NotificationDto>> GetMyNotificationsAsync(
        NotificationQueryDto query,
        CancellationToken cancellationToken = default);

    Task<NotificationUnreadCountDto> GetUnreadCountAsync(CancellationToken cancellationToken = default);

    Task<NotificationDto> MarkAsReadAsync(long notificationId, CancellationToken cancellationToken = default);

    Task<int> MarkAllAsReadAsync(CancellationToken cancellationToken = default);
}

public class NotificationService : INotificationService
{
    private readonly INotificationRepository _notificationRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IEmailSender? _emailSender;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IConfiguration? _configuration;
    private readonly ILogger<NotificationService>? _logger;
    private readonly INotificationRealtimeBuffer? _realtimeBuffer;
    private readonly INotificationRealtimePublisher? _realtimePublisher;

    public NotificationService(
        INotificationRepository notificationRepository,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IEmailSender? emailSender = null,
        IServiceScopeFactory? scopeFactory = null,
        IConfiguration? configuration = null,
        ILogger<NotificationService>? logger = null,
        INotificationRealtimeBuffer? realtimeBuffer = null,
        INotificationRealtimePublisher? realtimePublisher = null)
    {
        _notificationRepository = notificationRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _emailSender = emailSender;
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _realtimeBuffer = realtimeBuffer;
        _realtimePublisher = realtimePublisher;
    }

    public async Task CreateForUserAsync(
        long userId,
        string type,
        string title,
        string message,
        string? linkUrl = null,
        bool sendCustomerEmailIfImportant = false,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var notification = new Notification
        {
            UserId = userId,
            Type = Truncate(type, 50),
            Title = Truncate(title, 200),
            Message = Truncate(message, 1000),
            LinkUrl = linkUrl == null ? null : Truncate(linkUrl, 500),
            IsRead = false,
            CreatedAt = now
        };

        await _notificationRepository.AddAsync(notification, cancellationToken);
        _realtimeBuffer?.EnqueueCreated(notification);

        if (sendCustomerEmailIfImportant &&
            NotificationTypes.CustomerEmailMilestones.Contains(type) &&
            IsEmailEnabled())
        {
            var email = await _notificationRepository.GetUserEmailByIdAsync(userId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(email))
            {
                DispatchEmailInBackground(email, notification.Title, notification.Message, notification.Type);
            }
        }
    }

    public async Task CreateForRolesAsync(
        IReadOnlyCollection<string> roleNames,
        string type,
        string title,
        string message,
        string? linkUrl = null,
        CancellationToken cancellationToken = default)
    {
        var userIds = await _notificationRepository.GetActiveUserIdsByRolesAsync(roleNames, cancellationToken);
        if (userIds.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var notifications = userIds.Select(uid => new Notification
        {
            UserId = uid,
            Type = Truncate(type, 50),
            Title = Truncate(title, 200),
            Message = Truncate(message, 1000),
            LinkUrl = linkUrl == null ? null : Truncate(linkUrl, 500),
            IsRead = false,
            CreatedAt = now
        }).ToList();

        await _notificationRepository.AddRangeAsync(notifications, cancellationToken);
        _realtimeBuffer?.EnqueueCreatedRange(notifications);
    }

    public async Task<PagedResult<NotificationDto>> GetMyNotificationsAsync(
        NotificationQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        return await _notificationRepository.GetPagedByUserAsync(userId, query, cancellationToken);
    }

    public async Task<NotificationUnreadCountDto> GetUnreadCountAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var count = await _notificationRepository.GetUnreadCountAsync(userId, cancellationToken);
        return new NotificationUnreadCountDto { UnreadCount = count };
    }

    public async Task<NotificationDto> MarkAsReadAsync(
        long notificationId,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var notification = await _notificationRepository.GetByIdAsync(notificationId, cancellationToken)
            ?? throw new NotFoundException("Notification", notificationId);

        if (notification.UserId != userId)
        {
            throw BusinessException.Forbidden("Bạn không có quyền truy cập thông báo này.");
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (_realtimePublisher != null)
            {
                try
                {
                    var unreadCount = await _notificationRepository.GetUnreadCountAsync(userId, cancellationToken);
                    await _realtimePublisher.PublishReadStateChangedAsync(userId, unreadCount, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Failed to push read-state update for user {UserId}.", userId);
                }
            }
        }

        return new NotificationDto
        {
            NotificationId = notification.NotificationId,
            Type = notification.Type,
            Title = notification.Title,
            Message = notification.Message,
            LinkUrl = notification.LinkUrl,
            IsRead = notification.IsRead,
            CreatedAt = notification.CreatedAt
        };
    }

    public async Task<int> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var updated = await _notificationRepository.MarkAllAsReadAsync(userId, cancellationToken);
        if (updated > 0 && _realtimePublisher != null)
        {
            try
            {
                await _realtimePublisher.PublishReadStateChangedAsync(userId, 0, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to push mark-all-read update for user {UserId}.", userId);
            }
        }
        return updated;
    }

    private bool IsEmailEnabled()
    {
        var raw = _configuration?["Notifications:EmailEnabled"];
        return !bool.TryParse(raw, out var enabled) || enabled;
    }

    private void DispatchEmailInBackground(string toEmail, string subject, string message, string notificationType)
    {
        if (_scopeFactory == null && _emailSender == null)
        {
            return;
        }

        var htmlBody = $"<div style=\"font-family:Arial,sans-serif;line-height:1.5\"><h3>{System.Net.WebUtility.HtmlEncode(subject)}</h3><p>{System.Net.WebUtility.HtmlEncode(message)}</p></div>";

        _ = Task.Run(async () =>
        {
            try
            {
                if (_scopeFactory != null)
                {
                    using var scope = _scopeFactory.CreateScope();
                    var sender = scope.ServiceProvider.GetService<IEmailSender>();
                    if (sender != null)
                    {
                        await sender.SendEmailAsync(toEmail, $"[KHO SÀN+] {subject}", htmlBody, message, CancellationToken.None);
                    }
                }
                else if (_emailSender != null)
                {
                    await _emailSender.SendEmailAsync(toEmail, $"[KHO SÀN+] {subject}", htmlBody, message, CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to send notification email for type {NotificationType}.", notificationType);
            }
        });
    }

    private long RequireCurrentUserId()
        => _currentUser.UserId ?? throw BusinessException.Unauthorized();

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}
