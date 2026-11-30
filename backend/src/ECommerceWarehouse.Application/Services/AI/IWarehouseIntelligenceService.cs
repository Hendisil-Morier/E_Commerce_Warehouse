using ECommerceWarehouse.Application.DTOs.AI;

namespace ECommerceWarehouse.Application.Services.AI;

public interface IWarehouseIntelligenceService
{
    Task<StockoutForecastSummaryDto> GetWarehouseStockoutForecastAsync(
        long? warehouseId = null,
        int leadTimeDays = 3,
        int targetCoverDays = 14,
        CancellationToken cancellationToken = default);

    Task<StockoutForecastSummaryDto> GetSellerStockoutForecastAsync(
        int leadTimeDays = 3,
        int targetCoverDays = 14,
        CancellationToken cancellationToken = default);

    Task<PickingRoute2DDto> GetOptimizedPickingRouteAsync(
        long issueId,
        CancellationToken cancellationToken = default);
}
