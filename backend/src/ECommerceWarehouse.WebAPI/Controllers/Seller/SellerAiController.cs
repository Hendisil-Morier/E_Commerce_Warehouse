using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Seller;

[ApiController]
[Route("api/v1/seller/ai")]
[Authorize(Policy = RoleNames.Seller)]
[EnableRateLimiting(RateLimitingExtensions.AiSellerPolicy)]
public class SellerAiController : ControllerBase
{
    private readonly ISellerProductAiService _sellerProductAiService;

    public SellerAiController(ISellerProductAiService sellerProductAiService)
    {
        _sellerProductAiService = sellerProductAiService;
    }

    /// <summary>
    /// AI gợi ý mô tả sản phẩm và biến thể SKU cho màn S4 (chỉ tạo bản nháp, không tự lưu DB)
    /// </summary>
    [HttpPost("product-assist")]
    [ProducesResponseType(typeof(SellerProductAssistResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SellerProductAssistResponseDto>> GenerateProductAssist(
        [FromBody] SellerProductAssistRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _sellerProductAiService.GenerateProductAssistAsync(request, cancellationToken);
        return Ok(result);
    }
}
