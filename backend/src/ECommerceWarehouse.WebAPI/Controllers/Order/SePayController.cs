using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Order;

[ApiController]
[Route("api/v1/payments/sepay")]
[Produces("application/json")]
public class SePayController : ControllerBase
{
    private readonly ISePayService _sePayService;

    public SePayController(ISePayService sePayService)
    {
        _sePayService = sePayService;
    }

    /// <summary>
    /// Lấy thông tin chuyển khoản ngân hàng và ảnh VietQR động (SePay) cho đơn hàng của khách hàng
    /// </summary>
    [HttpGet("qr/{orderId:long}")]
    [Authorize(Policy = RoleNames.Customer)]
    [ProducesResponseType(typeof(SePayQrInfoResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOrderQr(long orderId, CancellationToken cancellationToken)
    {
        var result = await _sePayService.GetOrderQrInfoAsync(orderId, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Webhook chính thức nhận thông báo biến động số dư từ SePay (xác thực header Authorization: Apikey &lt;key&gt;)
    /// </summary>
    [HttpPost("webhook")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingExtensions.PaymentWebhookPolicy)]
    [ProducesResponseType(typeof(SePayWebhookResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> HandleWebhook(
        [FromBody] SePayWebhookPayloadDto payload,
        CancellationToken cancellationToken)
    {
        var authHeader = Request.Headers.Authorization.ToString();
        var result = await _sePayService.HandleWebhookAsync(authHeader, payload, cancellationToken);
        return Ok(result);
    }
}
