using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.WebAPI.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace ECommerceWarehouse.WebAPI.Services;

public sealed class SignalRNotificationPublisher : INotificationRealtimePublisher
{
    private readonly IHubContext<NotificationHub> _hubContext;

    public SignalRNotificationPublisher(IHubContext<NotificationHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public Task PublishNotificationAsync(
        long userId,
        NotificationDto notification,
        CancellationToken cancellationToken = default)
        => _hubContext.Clients
            .Group(NotificationHub.UserGroupName(userId))
            .SendAsync("ReceiveNotification", notification, cancellationToken);

    public Task PublishReadStateChangedAsync(
        long userId,
        int unreadCount,
        CancellationToken cancellationToken = default)
        => _hubContext.Clients
            .Group(NotificationHub.UserGroupName(userId))
            .SendAsync("NotificationReadUpdated", new { unreadCount }, cancellationToken);
}
