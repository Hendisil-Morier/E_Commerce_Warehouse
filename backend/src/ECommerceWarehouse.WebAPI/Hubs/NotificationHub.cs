using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ECommerceWarehouse.WebAPI.Hubs;

[Authorize]
public class NotificationHub : Hub
{
    public static string UserGroupName(long userId) => $"user:{userId}";

    public override async Task OnConnectedAsync()
    {
        var rawUserId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (long.TryParse(rawUserId, out var userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroupName(userId));
        }

        await base.OnConnectedAsync();
    }
}
