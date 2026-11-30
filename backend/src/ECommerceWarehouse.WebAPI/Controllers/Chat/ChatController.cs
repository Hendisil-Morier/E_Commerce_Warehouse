using ECommerceWarehouse.Application.DTOs.Chat;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.WebAPI.Hubs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace ECommerceWarehouse.WebAPI.Controllers.Chat;

[ApiController]
[Route("api/v1/chat")]
[Authorize]
[Produces("application/json")]
public class ChatController : ControllerBase
{
    private readonly IChatService _chatService;
    private readonly IHubContext<ChatHub> _hubContext;

    public ChatController(IChatService chatService, IHubContext<ChatHub> hubContext)
    {
        _chatService = chatService;
        _hubContext = hubContext;
    }

    [HttpPost("conversations")]
    [Authorize(Policy = RoleNames.Customer)]
    public async Task<ActionResult<ChatConversationDto>> StartConversation(
        [FromBody] StartConversationRequestDto request,
        CancellationToken cancellationToken)
        => Ok(await _chatService.StartOrGetConversationAsync(request.ShopId, cancellationToken));

    [HttpGet("conversations")]
    public async Task<ActionResult<List<ChatConversationDto>>> GetMyConversations(
        [FromQuery] string mode = "customer",
        CancellationToken cancellationToken = default)
        => Ok(await _chatService.GetMyConversationsAsync(mode, cancellationToken));

    [HttpGet("conversations/{conversationId:long}/messages")]
    public async Task<ActionResult<List<ChatMessageDto>>> GetMessages(
        long conversationId,
        CancellationToken cancellationToken)
        => Ok(await _chatService.GetMessagesAsync(conversationId, cancellationToken));

    [HttpPost("conversations/{conversationId:long}/messages")]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(
        long conversationId,
        [FromBody] SendChatMessageRequestDto request,
        CancellationToken cancellationToken)
    {
        var sent = await _chatService.SendMessageAsync(conversationId, request.Content, cancellationToken);
        await _hubContext.Clients
            .Group(ChatHub.GroupName(conversationId))
            .SendAsync("ReceiveMessage", sent, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, sent);
    }
}
