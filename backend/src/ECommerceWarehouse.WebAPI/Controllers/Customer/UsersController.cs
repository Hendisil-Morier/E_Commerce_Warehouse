using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Customer;

[ApiController]
[Route("api/v1/users/me")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;

    public UsersController(IUserService userService)
    {
        _userService = userService;
    }

    public sealed class UploadAvatarFormRequest
    {
        public IFormFile? File { get; set; }
    }

    /// <summary>
    /// Lấy thông tin hồ sơ của người dùng hiện tại
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfileDto>> GetProfile(CancellationToken cancellationToken)
    {
        var result = await _userService.GetCurrentUserProfileAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Cập nhật thông tin hồ sơ (Họ tên, Số điện thoại, Ảnh đại diện)
    /// </summary>
    [HttpPut]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfileDto>> UpdateProfile(
        [FromBody] UpdateProfileRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _userService.UpdateCurrentUserProfileAsync(request, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Tải lên ảnh đại diện mới cho tài khoản đang đăng nhập (áp dụng cho tất cả vai trò)
    /// </summary>
    [HttpPost("avatar")]
    [EnableRateLimiting(RateLimitingExtensions.FileUploadPolicy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfileDto>> UploadAvatar(
        [FromForm] UploadAvatarFormRequest form,
        CancellationToken cancellationToken)
    {
        await using var stream = form.File?.OpenReadStream();
        var input = new UploadImageInput
        {
            FileName = form.File?.FileName ?? string.Empty,
            ContentType = form.File?.ContentType ?? string.Empty,
            SizeBytes = form.File?.Length ?? 0,
            Content = stream
        };

        var result = await _userService.UploadCurrentUserAvatarAsync(input, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Xóa ảnh đại diện hiện tại của tài khoản đang đăng nhập (quay về hiển thị chữ cái đầu)
    /// </summary>
    [HttpDelete("avatar")]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfileDto>> RemoveAvatar(CancellationToken cancellationToken)
    {
        var result = await _userService.RemoveCurrentUserAvatarAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Đổi mật khẩu tài khoản
    /// </summary>
    [HttpPut("password")]
    [EnableRateLimiting(RateLimitingExtensions.AuthSensitivePolicy)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        await _userService.ChangePasswordAsync(request, cancellationToken);
        return Ok(new { success = true, message = "Đổi mật khẩu thành công!" });
    }
}
