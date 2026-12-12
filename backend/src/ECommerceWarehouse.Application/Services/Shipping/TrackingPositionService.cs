using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Domain.Constants;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.Application.Services;

public interface ITrackingPositionService
{
    double? CalculateDistanceKm(decimal? lat1, decimal? lng1, decimal? lat2, decimal? lng2);
    int CalculateEtaDays(decimal? warehouseLat, decimal? warehouseLng, decimal? destLat, decimal? destLng);
    DateTime CalculateEstimatedDeliveryAt(DateTime shippedAt, decimal? warehouseLat, decimal? warehouseLng, decimal? destLat, decimal? destLng);
    TrackingEstimatedPositionDto ComputeEstimatedPosition(
        string sellerOrderStatus,
        OrderShipmentDto? shipment,
        decimal? warehouseLat,
        decimal? warehouseLng,
        decimal? destLat,
        decimal? destLng,
        DateTime? nowUtc = null);
    void PopulateOrderTracking(OrderDetailDto order, DateTime? nowUtc = null);
}

public class TrackingPositionService : ITrackingPositionService
{
    private readonly IConfiguration? _configuration;

    public TrackingPositionService(IConfiguration? configuration = null)
    {
        _configuration = configuration;
    }

    public double? CalculateDistanceKm(decimal? lat1, decimal? lng1, decimal? lat2, decimal? lng2)
    {
        if (!lat1.HasValue || !lng1.HasValue || !lat2.HasValue || !lng2.HasValue)
        {
            return null;
        }

        const double earthRadiusKm = 6371.0;
        var dLat = DegreesToRadians((double)(lat2.Value - lat1.Value));
        var dLng = DegreesToRadians((double)(lng2.Value - lng1.Value));

        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(DegreesToRadians((double)lat1.Value)) *
                Math.Cos(DegreesToRadians((double)lat2.Value)) *
                Math.Sin(dLng / 2) * Math.Sin(dLng / 2);

        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return earthRadiusKm * c;
    }

    public int CalculateEtaDays(decimal? warehouseLat, decimal? warehouseLng, decimal? destLat, decimal? destLng)
    {
        var under50 = ReadIntConfig("Tracking:EtaRules:Under50KmDays", 1);
        var under300 = ReadIntConfig("Tracking:EtaRules:Under300KmDays", 2);
        var under1000 = ReadIntConfig("Tracking:EtaRules:Under1000KmDays", 3);
        var over1000 = ReadIntConfig("Tracking:EtaRules:Over1000KmDays", 5);
        var defaultDays = ReadIntConfig("Tracking:EtaRules:DefaultDaysIfNoCoords", 3);

        var distance = CalculateDistanceKm(warehouseLat, warehouseLng, destLat, destLng);
        if (!distance.HasValue)
        {
            return defaultDays;
        }

        if (distance.Value < 50.0) return under50;
        if (distance.Value <= 300.0) return under300;
        if (distance.Value <= 1000.0) return under1000;
        return over1000;
    }

    public DateTime CalculateEstimatedDeliveryAt(
        DateTime shippedAt,
        decimal? warehouseLat,
        decimal? warehouseLng,
        decimal? destLat,
        decimal? destLng)
    {
        var days = CalculateEtaDays(warehouseLat, warehouseLng, destLat, destLng);
        return shippedAt.AddDays(days);
    }

    public TrackingEstimatedPositionDto ComputeEstimatedPosition(
        string sellerOrderStatus,
        OrderShipmentDto? shipment,
        decimal? warehouseLat,
        decimal? warehouseLng,
        decimal? destLat,
        decimal? destLng,
        DateTime? nowUtc = null)
    {
        var shippingStatus = shipment?.ShippingStatus;

        if (sellerOrderStatus == SellerOrderStatuses.Delivered ||
            sellerOrderStatus == "Completed" ||
            shippingStatus == ShippingStatuses.Delivered)
        {
            return BuildPoint(destLat ?? warehouseLat, destLng ?? warehouseLng, 1.0);
        }

        var isShippedOrStopped =
            sellerOrderStatus == SellerOrderStatuses.Shipped ||
            sellerOrderStatus == SellerOrderStatuses.DeliveryFailed ||
            sellerOrderStatus == SellerOrderStatuses.Returned ||
            shippingStatus is ShippingStatuses.PickedUp or ShippingStatuses.InTransit or ShippingStatuses.Failed or ShippingStatuses.Returned;

        if (!isShippedOrStopped)
        {
            return BuildPoint(warehouseLat, warehouseLng, 0.0);
        }

        var shippedAt = shipment?.ShippedAt ?? shipment?.CreatedAt;
        var estimatedDeliveryAt = shipment?.EstimatedDeliveryAt;
        if (!shippedAt.HasValue || !estimatedDeliveryAt.HasValue)
        {
            var fallbackProgress = shippingStatus == ShippingStatuses.InTransit ? 0.5 : 0.2;
            return InterpolatePoint(warehouseLat, warehouseLng, destLat, destLng, fallbackProgress);
        }

        var referenceNow = nowUtc ?? DateTime.UtcNow;
        if (sellerOrderStatus is SellerOrderStatuses.DeliveryFailed or SellerOrderStatuses.Returned ||
            shippingStatus is ShippingStatuses.Failed or ShippingStatuses.Returned)
        {
            var stopEvent = shipment?.TrackingEvents?
                .Where(e => e.Milestone is "Failed" or "Returned")
                .OrderByDescending(e => e.EventTime)
                .FirstOrDefault()
                ?? shipment?.TrackingEvents?.OrderByDescending(e => e.EventTime).FirstOrDefault();

            if (stopEvent != null)
            {
                referenceNow = stopEvent.EventTime;
            }
        }

        // Chỗ duy nhất chia thời gian cho Tracking:TimeScale ở bước đọc (mặc định 1; Development = 1440 -> 1 phút = 1 ngày).
        var timeScale = Math.Max(1.0, ReadDoubleConfig("Tracking:TimeScale", 1.0));
        var scaledDurationSeconds = (estimatedDeliveryAt.Value - shippedAt.Value).TotalSeconds / timeScale;
        if (scaledDurationSeconds <= 0)
        {
            return BuildPoint(destLat ?? warehouseLat, destLng ?? warehouseLng, 1.0);
        }

        var elapsedSeconds = (referenceNow - shippedAt.Value).TotalSeconds;
        var progress = Math.Clamp(elapsedSeconds / scaledDurationSeconds, 0.0, 1.0);
        return InterpolatePoint(warehouseLat, warehouseLng, destLat, destLng, progress);
    }

    public void PopulateOrderTracking(OrderDetailDto order, DateTime? nowUtc = null)
    {
        foreach (var so in order.SellerOrders)
        {
            so.IsEstimated = true;
            so.Destination ??= new TrackingPointDto
            {
                Lat = order.ShippingLatitude,
                Lng = order.ShippingLongitude
            };
            so.EstimatedDeliveryAt = so.Shipment?.EstimatedDeliveryAt;
            so.EstimatedPosition = ComputeEstimatedPosition(
                so.Status,
                so.Shipment,
                so.Warehouse?.Lat,
                so.Warehouse?.Lng,
                so.Destination.Lat,
                so.Destination.Lng,
                nowUtc);
        }
    }

    private static TrackingEstimatedPositionDto InterpolatePoint(
        decimal? whLat,
        decimal? whLng,
        decimal? destLat,
        decimal? destLng,
        double progress)
    {
        if (!whLat.HasValue || !whLng.HasValue || !destLat.HasValue || !destLng.HasValue)
        {
            return BuildPoint(whLat ?? destLat, whLng ?? destLng, progress);
        }

        var lat = whLat.Value + (destLat.Value - whLat.Value) * (decimal)progress;
        var lng = whLng.Value + (destLng.Value - whLng.Value) * (decimal)progress;
        return BuildPoint(Math.Round(lat, 6), Math.Round(lng, 6), Math.Round(progress, 4));
    }

    private static TrackingEstimatedPositionDto BuildPoint(decimal? lat, decimal? lng, double progress) => new()
    {
        Lat = lat,
        Lng = lng,
        Progress = Math.Round(Math.Clamp(progress, 0.0, 1.0), 4)
    };

    private static double DegreesToRadians(double deg) => deg * (Math.PI / 180.0);

    private int ReadIntConfig(string key, int defaultValue)
        => int.TryParse(_configuration?[key], out var parsed) && parsed > 0 ? parsed : defaultValue;

    private double ReadDoubleConfig(string key, double defaultValue)
        => double.TryParse(_configuration?[key], out var parsed) && parsed > 0 ? parsed : defaultValue;
}
