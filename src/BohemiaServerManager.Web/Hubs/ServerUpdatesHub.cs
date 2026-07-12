using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BohemiaServerManager.Web.Hubs;

[Authorize]
public sealed class ServerUpdatesHub : Hub
{
    public Task JoinServerGroup(Guid serverId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"server:{serverId}");

    public Task LeaveServerGroup(Guid serverId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"server:{serverId}");
}
