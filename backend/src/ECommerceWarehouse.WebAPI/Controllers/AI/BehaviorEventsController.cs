using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.AI;

[ApiController]
[Route("api/v1/events")]
[EnableRateLimiting(RateLimitingExtensions.BehaviorTrackingPolicy)]
public sealed class BehaviorEventsController : ControllerBase
{
    private readonly IBehaviorTrackingService _trackingService;

    public BehaviorEventsController(IBehaviorTrackingService trackingService)
    {
        _trackingService = trackingService;
    }

    /// <summary>
    /// Ghi nhận sự kiện hành vi duyệt web / tìm kiếm / click gợi ý.
    /// Hỗ trợ cả guest (SessionId) và authenticated user (UserId đọc từ JWT, chống giả mạo).
    /// </summary>
    [HttpPost("track")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(TrackBehaviorEventResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TrackBehaviorEventResponseDto>> TrackEvent(
        [FromBody] TrackBehaviorEventRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _trackingService.TrackEventAsync(request, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Đồng bộ lịch sử duyệt web ẩn danh (Guest SessionId) sang tài khoản vừa đăng nhập.
    /// </summary>
    [HttpPost("merge-session")]
    [Authorize]
    [ProducesResponseType(typeof(MergeGuestSessionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<MergeGuestSessionResponseDto>> MergeGuestSession(
        [FromBody] MergeGuestSessionRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _trackingService.MergeGuestSessionAsync(request, cancellationToken);
        return Ok(result);
    }
}
