using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Identity;

[ApiController]
[Route("api/v1/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    /// <summary>
    /// Đăng ký tài khoản mới (Customer hoặc Seller)
    /// </summary>
    /// <param name="model">Dữ liệu đăng ký</param>
    /// <returns>Thông tin tài khoản và JWT token</returns>
    [HttpPost("register")]
    [EnableRateLimiting(RateLimitingExtensions.AuthRegisterPolicy)]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register([FromBody] RegisterRequestDto model)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
        var result = await _authService.RegisterAsync(model, ipAddress);
        return Ok(new { success = true, data = result, message = "Đăng ký thành công!" });
    }

    /// <summary>
    /// Đăng nhập tài khoản hệ thống bằng Email hoặc Username
    /// </summary>
    /// <param name="model">Thông tin đăng nhập</param>
    /// <returns>Thông tin tài khoản và JWT token</returns>
    [HttpPost("login")]
    [EnableRateLimiting(RateLimitingExtensions.AuthLoginPolicy)]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Login([FromBody] LoginRequestDto model)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
        var result = await _authService.LoginAsync(model, ipAddress);
        return Ok(new { success = true, data = result, message = "Đăng nhập thành công!" });
    }

    /// <summary>
    /// Đổi Refresh Token lấy Access Token và Refresh Token mới (đồng thời tải lại quyền mới nhất từ DB)
    /// </summary>
    [HttpPost("refresh")]
    [EnableRateLimiting(RateLimitingExtensions.AuthRefreshPolicy)]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Refresh(
        [FromBody] RefreshTokenRequestDto model,
        CancellationToken cancellationToken)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
        var result = await _authService.RefreshTokenAsync(model, ipAddress, cancellationToken);
        return Ok(new { success = true, data = result, message = "Làm mới phiên đăng nhập thành công!" });
    }

    /// <summary>
    /// Đăng xuất tài khoản và thu hồi Refresh Token
    /// </summary>
    /// <param name="model">Token cần thu hồi</param>
    /// <param name="cancellationToken">Cancellation token</param>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Logout(
        [FromBody] LogoutRequestDto model,
        CancellationToken cancellationToken)
    {
        await _authService.LogoutAsync(model, cancellationToken);
        return Ok(new { success = true, message = "Đăng xuất thành công!" });
    }
}
