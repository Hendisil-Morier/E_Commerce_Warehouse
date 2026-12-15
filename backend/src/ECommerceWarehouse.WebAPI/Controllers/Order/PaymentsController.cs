using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Order;

[ApiController]
[Route("api/v1/orders/{orderId:long}/payments")]
[Authorize(Policy = RoleNames.Customer)]
public class PaymentsController : ControllerBase
{
    private readonly IOrderService _orderService;
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;

    public PaymentsController(
        IOrderService orderService,
        IWebHostEnvironment environment,
        IConfiguration configuration)
    {
        _orderService = orderService;
        _environment = environment;
        _configuration = configuration;
    }

    private bool IsSandboxPaymentAllowed =>
        _environment.IsDevelopment() ||
        _configuration.GetValue<bool>("Payments:AllowSandboxCallback");

    /// <summary>
    /// Khởi tạo hoặc xác nhận thanh toán COD cho đơn hàng của khách hàng hiện tại
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(PaymentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PaymentDto>> CreatePayment(
        long orderId,
        [FromBody] CreatePaymentRequestDto request,
        CancellationToken cancellationToken)
    {
        if (request.PaymentMethod != PaymentMethods.COD && !IsSandboxPaymentAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Forbidden",
                Detail = "Thanh toán trực tuyến bắt buộc phải xác thực qua cổng SePay VietQR ở môi trường Production.",
                Status = StatusCodes.Status403Forbidden
            });
        }

        var result = await _orderService.CreateCodPaymentAsync(orderId, request, cancellationToken);
        return Created($"/api/v1/orders/{orderId}/payments/{result.PaymentId}", result);
    }

    /// <summary>
    /// Callback xác nhận thanh toán trực tuyến idempotent (chỉ dành cho Admin ở Development hoặc khi Payments:AllowSandboxCallback=true; VietQR SePay dùng webhook riêng có xác thực Apikey)
    /// </summary>
    [HttpPost("/api/v1/payments/callback/{provider}")]
    [Authorize(Policy = RoleNames.Admin)]
    [ProducesResponseType(typeof(PaymentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PaymentDto>> ProcessPaymentCallback(
        string provider,
        [FromBody] PaymentCallbackRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!IsSandboxPaymentAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Forbidden",
                Detail = "Endpoint callback thanh toán sandbox bị tắt ở môi trường Production. Vui lòng dùng SePay Webhook.",
                Status = StatusCodes.Status403Forbidden
            });
        }

        var result = await _orderService.ProcessPaymentCallbackAsync(provider, request, cancellationToken);
        return Ok(result);
    }
}
