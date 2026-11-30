using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Catalog;

[ApiController]
[Route("api/v1/ai/chat")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingExtensions.AiChatPolicy)]
public class StorefrontChatController : ControllerBase
{
    private readonly IStorefrontChatService _chatService;

    public StorefrontChatController(IStorefrontChatService chatService)
    {
        _chatService = chatService;
    }

    /// <summary>
    /// Chatbot tư vấn mua sắm trên Storefront kèm Product Card thật từ MySQL (2-Step Pipeline + Fast-path 0-token)
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(StorefrontChatResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<StorefrontChatResponseDto>> Chat(
        [FromBody] StorefrontChatRequestDto request,
        [FromHeader(Name = "X-Session-Id")] string? headerSessionId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId) && !string.IsNullOrWhiteSpace(headerSessionId))
        {
            request.SessionId = headerSessionId.Trim();
        }

        var response = await _chatService.HandleChatAsync(request, cancellationToken);
        return Ok(response);
    }
}
