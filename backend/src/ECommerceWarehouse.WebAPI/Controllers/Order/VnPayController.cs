using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Order;

[ApiController]
[Route("api/v1/payments/vnpay")]
[Produces("application/json")]
public class VnPayController : ControllerBase
{
    private readonly IVnPayService _vnPayService;

    public VnPayController(IVnPayService vnPayService)
    {
        _vnPayService = vnPayService;
    }

    /// <summary>
    /// Tạo liên kết thanh toán VNPay Sandbox (ký HMAC-SHA512) cho đơn hàng PendingPayment của khách hàng
    /// </summary>
    [HttpPost("create-url/{orderId:long}")]
    [Authorize(Policy = RoleNames.Customer)]
    [ProducesResponseType(typeof(VnPayCreateUrlResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreatePaymentUrl(long orderId, CancellationToken cancellationToken)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";
        var result = await _vnPayService.CreatePaymentUrlAsync(orderId, ip, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Webhook IPN chính thức của VNPay (xác thực chữ ký HMAC-SHA512 + idempotent)
    /// </summary>
    [HttpGet("ipn")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(VnPayIpnResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> HandleIpn(CancellationToken cancellationToken)
    {
        var queryDict = Request.Query.ToDictionary(k => k.Key, v => v.Value.ToString());
        var result = await _vnPayService.HandleIpnAsync(queryDict, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Xác thực ReturnUrl từ trình duyệt khách sau khi hoàn tất tại cổng VNPay
    /// </summary>
    [HttpGet("return")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(VnPayReturnResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> HandleReturn(CancellationToken cancellationToken)
    {
        var queryDict = Request.Query.ToDictionary(k => k.Key, v => v.Value.ToString());
        var result = await _vnPayService.HandleReturnAsync(queryDict, cancellationToken);
        return Ok(result);
    }
}
