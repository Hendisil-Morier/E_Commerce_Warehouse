using System.Security.Claims;
using ECommerceWarehouse.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ECommerceWarehouse.WebAPI.Hubs;

[Authorize]
public class ChatHub : Hub
{
    private readonly IChatService _chatService;

    public ChatHub(IChatService chatService)
    {
        _chatService = chatService;
    }

    public static string GroupName(long conversationId) => $"conv:{conversationId}";

    public async Task JoinConversation(long conversationId)
    {
        var rawUserId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(rawUserId, out var userId))
        {
            throw new HubException("Không xác thực được tài khoản.");
        }

        var allowed = await _chatService.CanUserAccessConversationAsync(conversationId, userId, Context.ConnectionAborted);
        if (!allowed)
        {
            throw new HubException("Bạn không có quyền truy cập cuộc hội thoại này.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(conversationId));
    }

    public async Task LeaveConversation(long conversationId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(conversationId));
    }
}
