using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/ai")]
[Authorize(Policy = RoleNames.Admin)]
[EnableRateLimiting(RateLimitingExtensions.AiAdminPolicy)]
public class AdminAiController : ControllerBase
{
    private readonly IAdminProductModerationAiService _moderationAiService;

    public AdminAiController(IAdminProductModerationAiService moderationAiService)
    {
        _moderationAiService = moderationAiService;
    }

    /// <summary>
    /// AI kiểm duyệt sản phẩm Hybrid 2 tầng (Rule 0-token + Gemini) cho màn A3 — không tự động duyệt/từ chối
    /// </summary>
    [HttpPost("products/{productId:long}/moderation-check")]
    [ProducesResponseType(typeof(ProductModerationAiResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ProductModerationAiResultDto>> CheckProductModeration(
        long productId,
        [FromBody] AdminProductModerationRequestDto? request,
        CancellationToken cancellationToken)
    {
        var result = await _moderationAiService.CheckProductAsync(productId, request, cancellationToken);
        return Ok(result);
    }
}
