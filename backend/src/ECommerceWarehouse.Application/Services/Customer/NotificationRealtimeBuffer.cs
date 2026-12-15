using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Domain.Entities.Customer;
using Microsoft.Extensions.Logging;

namespace ECommerceWarehouse.Application.Services;

public sealed class NotificationRealtimeBuffer : INotificationRealtimeBuffer
{
    private readonly List<Notification> _pending = [];
    private readonly INotificationRealtimePublisher? _publisher;
    private readonly ILogger<NotificationRealtimeBuffer>? _logger;

    public NotificationRealtimeBuffer(
        INotificationRealtimePublisher? publisher = null,
        ILogger<NotificationRealtimeBuffer>? logger = null)
    {
        _publisher = publisher;
        _logger = logger;
    }

    public void EnqueueCreated(Notification notification)
    {
        _pending.Add(notification);
    }

    public void EnqueueCreatedRange(IEnumerable<Notification> notifications)
    {
        _pending.AddRange(notifications);
    }

    public void Clear()
    {
        _pending.Clear();
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var batch = _pending.ToList();
        _pending.Clear();

        if (_publisher == null)
        {
            return;
        }

        foreach (var item in batch)
        {
            var dto = new NotificationDto
            {
                NotificationId = item.NotificationId,
                Type = item.Type,
                Title = item.Title,
                Message = item.Message,
                LinkUrl = item.LinkUrl,
                IsRead = item.IsRead,
                CreatedAt = item.CreatedAt
            };

            try
            {
                await _publisher.PublishNotificationAsync(item.UserId, dto, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(
                    ex,
                    "Failed to push real-time notification {NotificationId} to user {UserId}.",
                    item.NotificationId,
                    item.UserId);
            }
        }
    }
}
