using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Warehouse;

[ApiController]
public class WarehouseIntelligenceController : ControllerBase
{
    private readonly IWarehouseIntelligenceService _warehouseIntelligenceService;

    public WarehouseIntelligenceController(IWarehouseIntelligenceService warehouseIntelligenceService)
    {
        _warehouseIntelligenceService = warehouseIntelligenceService;
    }

    /// <summary>
    /// Dự báo hết hàng toàn kho sàn — thuật toán 0-token (Weighted Sales Velocity + DOS)
    /// </summary>
    [HttpGet("api/v1/warehouse/analytics/stockout-forecast")]
    [Authorize(Policy = RoleNames.WarehouseManager)]
    [ProducesResponseType(typeof(StockoutForecastSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockoutForecastSummaryDto>> GetWarehouseStockoutForecast(
        [FromQuery] long? warehouseId,
        [FromQuery] int leadTimeDays = 3,
        [FromQuery] int targetCoverDays = 14,
        CancellationToken cancellationToken = default)
    {
        var result = await _warehouseIntelligenceService.GetWarehouseStockoutForecastAsync(
            warehouseId, leadTimeDays, targetCoverDays, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Dự báo hết hàng cho các biến thể của Seller đang đăng nhập — thuật toán 0-token
    /// </summary>
    [HttpGet("api/v1/seller/analytics/stockout-forecast")]
    [Authorize(Policy = RoleNames.Seller)]
    [ProducesResponseType(typeof(StockoutForecastSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockoutForecastSummaryDto>> GetSellerStockoutForecast(
        [FromQuery] int leadTimeDays = 3,
        [FromQuery] int targetCoverDays = 14,
        CancellationToken cancellationToken = default)
    {
        var result = await _warehouseIntelligenceService.GetSellerStockoutForecastAsync(
            leadTimeDays, targetCoverDays, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Tối ưu lộ trình soạn hàng 2D cho phiếu xuất — thuật toán 0-token (Aisle-Aware Manhattan + Nearest Neighbor + 2-Opt)
    /// </summary>
    [HttpGet("api/v1/warehouse/issues/{issueId:long}/picking-route")]
    [Authorize(Roles = $"{RoleNames.WarehouseStaff},{RoleNames.WarehouseManager}")]
    [ProducesResponseType(typeof(PickingRoute2DDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PickingRoute2DDto>> GetOptimizedPickingRoute(
        long issueId,
        CancellationToken cancellationToken = default)
    {
        var result = await _warehouseIntelligenceService.GetOptimizedPickingRouteAsync(issueId, cancellationToken);
        return Ok(result);
    }
}
