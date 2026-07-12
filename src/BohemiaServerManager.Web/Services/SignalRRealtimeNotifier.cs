using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Web.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace BohemiaServerManager.Web.Services;

public sealed class SignalRRealtimeNotifier(IHubContext<ServerUpdatesHub> hubContext) : IRealtimeNotifier
{
    public Task ServerChangedAsync(Guid serverId, CancellationToken cancellationToken) =>
        hubContext.Clients.All.SendAsync("ServerChanged", serverId, cancellationToken);

    public Task DashboardChangedAsync(CancellationToken cancellationToken) =>
        hubContext.Clients.All.SendAsync("DashboardChanged", cancellationToken);

    public Task ConsoleLineAsync(Guid serverId, SteamCmdOutput output, CancellationToken cancellationToken) =>
        hubContext.Clients.Group($"server:{serverId}").SendAsync("ConsoleLine", output, cancellationToken);
}
