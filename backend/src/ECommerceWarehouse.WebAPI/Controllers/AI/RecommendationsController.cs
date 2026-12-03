using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.AI;

[ApiController]
[Route("api/v1/recommendations")]
[EnableRateLimiting(RateLimitingExtensions.RecommendationsPolicy)]
public sealed class RecommendationsController : ControllerBase
{
    private readonly IPersonalizedRecommendationService _recommendationService;
    private readonly IUserTasteProfileService _profileService;
    private readonly ICurrentUser _currentUser;

    public RecommendationsController(
        IPersonalizedRecommendationService recommendationService,
        IUserTasteProfileService profileService,
        ICurrentUser currentUser)
    {
        _recommendationService = recommendationService;
        _profileService = profileService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Gợi ý sản phẩm cá nhân hóa dành riêng cho từng khách hàng (Hybrid Ranking 0-token + Cold-start Fallback).
    /// BẢO MẬT: UserId chỉ đọc từ JWT (ICurrentUser), không bao giờ nhận từ query/body.
    /// </summary>
    [HttpGet("for-you")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ForYouRecommendationsResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ForYouRecommendationsResponseDto>> GetForYou(
        [FromQuery] int limit = 12,
        [FromQuery] string? recentProductIds = null,
        [FromHeader(Name = "X-Session-Id")] string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.IsAuthenticated ? _currentUser.UserId : null;
        var parsedRecent = ParseProductIds(recentProductIds);
        var result = await _recommendationService.GetForYouAsync(
            userId,
            sessionId,
            parsedRecent,
            limit,
            cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Danh sách sản phẩm vừa xem gần đây (hỗ trợ cả guest qua session/recentProductIds và user đã đăng nhập).
    /// </summary>
    [HttpGet("recently-viewed")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RecentlyViewedResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<RecentlyViewedResponseDto>> GetRecentlyViewed(
        [FromQuery] int limit = 10,
        [FromQuery] string? recentProductIds = null,
        [FromHeader(Name = "X-Session-Id")] string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.IsAuthenticated ? _currentUser.UserId : null;
        var parsedRecent = ParseProductIds(recentProductIds);
        var result = await _recommendationService.GetRecentlyViewedAsync(
            userId,
            sessionId,
            parsedRecent,
            limit,
            cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Sản phẩm thường được mua cùng (Association Rules: Support, Confidence, Lift + phụ kiện tương thích).
    /// </summary>
    [HttpGet("products/{productId:long}/frequently-bought-together")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(FrequentlyBoughtTogetherResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<FrequentlyBoughtTogetherResponseDto>> GetFrequentlyBoughtTogether(
        long productId,
        [FromQuery] int limit = 6,
        CancellationToken cancellationToken = default)
    {
        var result = await _recommendationService.GetFrequentlyBoughtTogetherAsync(productId, limit, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Gợi ý thông minh cho Giỏ hàng (Smart Cart): ưu tiên phụ kiện bổ sung và hàng mua kèm theo giỏ hiện tại.
    /// </summary>
    [HttpGet("cart-suggestions")]
    [Authorize(Roles = RoleNames.Customer)]
    [ProducesResponseType(typeof(SmartCartSuggestionsResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SmartCartSuggestionsResponseDto>> GetSmartCartSuggestions(
        [FromQuery] int limit = 8,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var result = await _recommendationService.GetSmartCartSuggestionsAsync(
            _currentUser.UserId.Value,
            limit,
            cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Ưu tiên hiển thị Flash Sale & Voucher phù hợp với sở thích/ngân sách người dùng (không thay đổi giá/điều kiện).
    /// </summary>
    [HttpGet("promotions")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PersonalizedPromotionsResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PersonalizedPromotionsResponseDto>> GetPersonalizedPromotions(
        [FromQuery] int limit = 10,
        [FromQuery] string? recentProductIds = null,
        [FromHeader(Name = "X-Session-Id")] string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.IsAuthenticated ? _currentUser.UserId : null;
        var parsedRecent = ParseProductIds(recentProductIds);
        var result = await _recommendationService.GetPersonalizedPromotionsAsync(
            userId,
            sessionId,
            parsedRecent,
            limit,
            cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Xem tóm tắt hồ sơ sở thích (User Taste Profile) của chính tài khoản đang đăng nhập (chống IDOR tuyệt đối).
    /// </summary>
    [HttpGet("my-profile")]
    [Authorize]
    [ProducesResponseType(typeof(UserTasteProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserTasteProfileDto>> GetMyTasteProfile(
        [FromHeader(Name = "X-Session-Id")] string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var profile = await _profileService.GetProfileAsync(
            _currentUser.UserId.Value,
            sessionId,
            null,
            cancellationToken);
        return Ok(profile);
    }

    private static List<long> ParseProductIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<long>();
        var result = new List<long>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, out var id) && id > 0)
            {
                result.Add(id);
                if (result.Count >= 25) break;
            }
        }
        return result;
    }
}
