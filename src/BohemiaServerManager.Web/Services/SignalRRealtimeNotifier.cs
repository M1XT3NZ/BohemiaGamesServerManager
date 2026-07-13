using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Web.Hubs;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;

namespace BohemiaServerManager.Web.Services;

public sealed class SignalRRealtimeNotifier(IHubContext<ServerUpdatesHub> hubContext) : IRealtimeNotifier
{
    private readonly ConcurrentDictionary<Guid, List<Action<Guid>>> _serverChangedSubscribers = new();
    private readonly List<Action> _dashboardChangedSubscribers = [];
    private readonly object _sync = new();

    public async Task ServerChangedAsync(Guid serverId, CancellationToken cancellationToken)
    {
        NotifyServerChanged(serverId);
        await hubContext.Clients.All.SendAsync("ServerChanged", serverId, cancellationToken);
    }

    public async Task DashboardChangedAsync(CancellationToken cancellationToken)
    {
        NotifyDashboardChanged();
        await hubContext.Clients.All.SendAsync("DashboardChanged", cancellationToken);
    }

    public Task ConsoleLineAsync(Guid serverId, SteamCmdOutput output, CancellationToken cancellationToken) =>
        hubContext.Clients.Group($"server:{serverId}").SendAsync("ConsoleLine", output, cancellationToken);

    public IDisposable SubscribeServerChanged(Guid serverId, Action<Guid> handler)
    {
        var handlers = _serverChangedSubscribers.GetOrAdd(serverId, _ => []);
        lock (_sync)
        {
            handlers.Add(handler);
        }

        return new Subscription(() =>
        {
            if (!_serverChangedSubscribers.TryGetValue(serverId, out var currentHandlers))
            {
                return;
            }

            lock (_sync)
            {
                currentHandlers.Remove(handler);
                if (currentHandlers.Count == 0)
                {
                    _serverChangedSubscribers.TryRemove(serverId, out _);
                }
            }
        });
    }

    public IDisposable SubscribeDashboardChanged(Action handler)
    {
        lock (_sync)
        {
            _dashboardChangedSubscribers.Add(handler);
        }

        return new Subscription(() =>
        {
            lock (_sync)
            {
                _dashboardChangedSubscribers.Remove(handler);
            }
        });
    }

    private void NotifyServerChanged(Guid serverId)
    {
        if (!_serverChangedSubscribers.TryGetValue(serverId, out var handlers))
        {
            return;
        }

        Action<Guid>[] snapshot;
        lock (_sync)
        {
            snapshot = handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            handler(serverId);
        }
    }

    private void NotifyDashboardChanged()
    {
        Action[] snapshot;
        lock (_sync)
        {
            snapshot = _dashboardChangedSubscribers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            handler();
        }
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                dispose();
            }
        }
    }
}
