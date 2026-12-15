using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Domain.Entities.Customer;

namespace ECommerceWarehouse.Application.Contracts.Services;

/// <summary>
/// Kênh đẩy thông báo real-time (SignalR) tới đúng người dùng đang kết nối.
/// </summary>
public interface INotificationRealtimePublisher
{
    Task PublishNotificationAsync(
        long userId,
        NotificationDto notification,
        CancellationToken cancellationToken = default);

    Task PublishReadStateChangedAsync(
        long userId,
        int unreadCount,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Bộ đệm Scoped gom các thông báo vừa thêm trong DbContext để chỉ đẩy real-time
/// SAU KHI UnitOfWork lưu/commit transaction thành công (có NotificationId thật và không đẩy khi rollback).
/// </summary>
public interface INotificationRealtimeBuffer
{
    void EnqueueCreated(Notification notification);
    void EnqueueCreatedRange(IEnumerable<Notification> notifications);
    void Clear();
    Task FlushAsync(CancellationToken cancellationToken = default);
}
