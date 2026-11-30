using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/intelligence")]
[Authorize(Roles = RoleNames.Admin)]
public sealed class AdminIntelligenceController : ControllerBase
{
    private readonly IBehaviorTrackingService _trackingService;
    private readonly ICustomerIntelligenceService _customerIntelligenceService;

    public AdminIntelligenceController(
        IBehaviorTrackingService trackingService,
        ICustomerIntelligenceService customerIntelligenceService)
    {
        _trackingService = trackingService;
        _customerIntelligenceService = customerIntelligenceService;
    }

    /// <summary>
    /// Báo cáo hiệu quả hệ thống gợi ý (Impression, Click, CTR, AddToCart, Purchase theo từng nguồn).
    /// </summary>
    [HttpGet("recommendation-analytics")]
    [ProducesResponseType(typeof(RecommendationAnalyticsSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<RecommendationAnalyticsSummaryDto>> GetRecommendationAnalytics(
        [FromQuery] int lookbackDays = 30,
        CancellationToken cancellationToken = default)
    {
        var result = await _trackingService.GetAnalyticsSummaryAsync(lookbackDays, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Customer Intelligence: phân nhóm khách hàng, dự đoán nhu cầu mua tiếp theo và cảnh báo nguy cơ rời bỏ (Churn Risk).
    /// </summary>
    [HttpGet("customers")]
    [ProducesResponseType(typeof(CustomerIntelligenceOverviewDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerIntelligenceOverviewDto>> GetCustomerIntelligence(
        [FromQuery] int lookbackDays = 365,
        [FromQuery] int maxCustomers = 100,
        CancellationToken cancellationToken = default)
    {
        var result = await _customerIntelligenceService.GetCustomerIntelligenceOverviewAsync(
            lookbackDays,
            maxCustomers,
            cancellationToken);
        return Ok(result);
    }
}
