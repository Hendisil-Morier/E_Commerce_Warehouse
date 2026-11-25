// Thư viện định nghĩa các Data Transfer Object phục vụ xác thực người dùng.
using ECommerceWarehouse.Application.DTOs.Identity;
// Thư viện cung cấp interface và nghiệp vụ xác thực người dùng.
using ECommerceWarehouse.Application.Services;
// Thư viện cung cấp các định nghĩa HTTP context và mã trạng thái HTTP.
using Microsoft.AspNetCore.Http;
// Thư viện cung cấp base controller và các action attribute của ASP.NET Core.
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Identity;

/// <summary>
/// API Controller quản lý các luồng xác thực người dùng, bao gồm đăng ký, đăng nhập và làm mới token.
/// Các ngoại lệ nghiệp vụ và định dạng sẽ được giải phóng cho GlobalExceptionMiddleware xử lý theo chuẩn RFC 7807 ProblemDetails.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
public class AuthController : ControllerBase
{
    /// <summary>
    /// Dịch vụ nghiệp vụ xác thực người dùng.
    /// </summary>
    private readonly IAuthService _authService;

    /// <summary>
    /// Khởi tạo controller xác thực với dịch vụ nghiệp vụ cần thiết.
    /// </summary>
    /// <param name="authService">Dịch vụ xử lý đăng ký, đăng nhập và cấp phát token.</param>
    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    /// <summary>
    /// Đăng ký tài khoản mới cho người dùng (Customer hoặc Seller).
    /// </summary>
    /// <param name="model">Dữ liệu đăng ký tài khoản gồm email, mật khẩu, họ tên, số điện thoại.</param>
    /// <param name="cancellationToken">Token thông báo hủy tác vụ bất đồng bộ.</param>
    /// <returns>Thông tin tài khoản mới cùng JWT Access Token và Refresh Token.</returns>
    /// <response code="200">Đăng ký thành công, trả về envelope dữ liệu và token.</response>
    /// <response code="400">Dữ liệu đầu vào sai định dạng hoặc thiếu trường bắt buộc (VALIDATION_ERROR).</response>
    /// <response code="409">Email hoặc tên đăng nhập đã tồn tại trong hệ thống (DUPLICATE_EMAIL / DUPLICATE_USERNAME).</response>
    [HttpPost("register")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(
        [FromBody] RegisterRequestDto model,
        CancellationToken cancellationToken)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
        var result = await _authService.RegisterAsync(model, ipAddress);
        return Ok(new { success = true, data = result, message = "Đăng ký thành công!" });
    }

    /// <summary>
    /// Đăng nhập tài khoản hệ thống bằng Email hoặc Username kèm mật khẩu.
    /// </summary>
    /// <param name="model">Thông tin đăng nhập gồm tài khoản (email/username) và mật khẩu.</param>
    /// <param name="cancellationToken">Token thông báo hủy tác vụ bất đồng bộ.</param>
    /// <returns>Thông tin người dùng kèm cặp Access Token và Refresh Token.</returns>
    /// <response code="200">Đăng nhập thành công, trả về envelope dữ liệu và token.</response>
    /// <response code="400">Dữ liệu đầu vào sai định dạng.</response>
    /// <response code="401">Thông tin đăng nhập sai hoặc không tìm thấy tài khoản (INVALID_CREDENTIALS / UNAUTHORIZED).</response>
    /// <response code="403">Tài khoản người dùng đang bị khóa (ACCOUNT_LOCKED).</response>
    [HttpPost("login")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequestDto model,
        CancellationToken cancellationToken)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
        var result = await _authService.LoginAsync(model, ipAddress);
        return Ok(new { success = true, data = result, message = "Đăng nhập thành công!" });
    }

    /// <summary>
    /// Đổi Refresh Token lấy Access Token và Refresh Token mới, đồng thời tải lại quyền hạn mới nhất từ DB.
    /// </summary>
    /// <param name="model">Dữ liệu chứa chuỗi Refresh Token cần làm mới.</param>
    /// <param name="cancellationToken">Token thông báo hủy tác vụ bất đồng bộ.</param>
    /// <returns>Thông tin phiên đăng nhập mới kèm cặp token mới.</returns>
    /// <response code="200">Làm mới phiên đăng nhập thành công.</response>
    /// <response code="400">Refresh token rỗng hoặc không đúng quy cách.</response>
    /// <response code="401">Refresh token đã hết hạn, đã bị thu hồi hoặc không hợp lệ (INVALID_REFRESH_TOKEN).</response>
    /// <response code="403">Tài khoản người dùng đang bị khóa (ACCOUNT_LOCKED).</response>
    [HttpPost("refresh")]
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
