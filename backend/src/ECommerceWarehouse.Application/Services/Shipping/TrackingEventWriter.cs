using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;

namespace ECommerceWarehouse.Application.Services;

/// <summary>
/// Dịch vụ tập trung duy nhất ghi nhận các mốc sự kiện hành trình vào OrderStatusHistory và ShipmentTrackingEvents.
/// </summary>
public interface ITrackingEventWriter
{
    Task WriteOrderStatusEventAsync(
        long orderId,
        long? sellerOrderId,
        string? fromStatus,
        string toStatus,
        string? reason,
        long? changedBy,
        DateTime? eventTime = null,
        CancellationToken cancellationToken = default);

    Task WriteShipmentEventAsync(
        long shipmentId,
        string milestone,
        string title,
        string? description = null,
        string? locationName = null,
        decimal? latitude = null,
        decimal? longitude = null,
        long? createdByUserId = null,
        DateTime? eventTime = null,
        CancellationToken cancellationToken = default);
}

public class TrackingEventWriter : ITrackingEventWriter
{
    private readonly IOrderRepository _orderRepository;
    private readonly IShipmentRepository? _shipmentRepository;

    public TrackingEventWriter(
        IOrderRepository orderRepository,
        IShipmentRepository? shipmentRepository = null)
    {
        _orderRepository = orderRepository;
        _shipmentRepository = shipmentRepository;
    }

    public Task WriteOrderStatusEventAsync(
        long orderId,
        long? sellerOrderId,
        string? fromStatus,
        string toStatus,
        string? reason,
        long? changedBy,
        DateTime? eventTime = null,
        CancellationToken cancellationToken = default)
    {
        return _orderRepository.AddStatusHistoryAsync(new OrderStatusHistory
        {
            OrderId = orderId,
            SellerOrderId = sellerOrderId,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            Reason = reason,
            ChangedBy = changedBy,
            CreatedAt = eventTime ?? DateTime.UtcNow
        }, cancellationToken);
    }

    public Task WriteShipmentEventAsync(
        long shipmentId,
        string milestone,
        string title,
        string? description = null,
        string? locationName = null,
        decimal? latitude = null,
        decimal? longitude = null,
        long? createdByUserId = null,
        DateTime? eventTime = null,
        CancellationToken cancellationToken = default)
    {
        if (_shipmentRepository == null)
        {
            throw new InvalidOperationException("IShipmentRepository is required to write shipment tracking events.");
        }

        return _shipmentRepository.AddTrackingEventAsync(new ShipmentTrackingEvent
        {
            ShipmentId = shipmentId,
            Milestone = milestone,
            Title = title,
            Description = description,
            LocationName = locationName,
            Latitude = latitude,
            Longitude = longitude,
            EventTime = eventTime ?? DateTime.UtcNow,
            CreatedByUserId = createdByUserId
        }, cancellationToken);
    }
}
