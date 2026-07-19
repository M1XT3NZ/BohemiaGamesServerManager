using System.Collections.Concurrent;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerConsoleBuffer : IServerConsoleBuffer, ISteamCmdConsoleBuffer
{
    private const int MaximumLines = 2000;
    private readonly ConcurrentDictionary<Guid, Queue<SteamCmdOutput>> _buffers = new();
    private readonly ConcurrentDictionary<Guid, List<Action<SteamCmdOutput>>> _subscribers = new();
    private readonly object _sync = new();

    public void Append(Guid serverId, string line, bool isError)
    {
        var output = new SteamCmdOutput(DateTimeOffset.UtcNow, line, isError);
        var queue = _buffers.GetOrAdd(serverId, _ => new Queue<SteamCmdOutput>());
        lock (_sync)
        {
            queue.Enqueue(output);
            while (queue.Count > MaximumLines)
            {
                queue.Dequeue();
            }
        }

        NotifySubscribers(serverId, output);
    }

    public IReadOnlyList<SteamCmdOutput> GetRecent(Guid serverId, int count)
    {
        if (!_buffers.TryGetValue(serverId, out var queue))
        {
            return [];
        }

        lock (_sync)
        {
            return queue.TakeLast(Math.Clamp(count, 1, MaximumLines)).ToArray();
        }
    }

    public IDisposable Subscribe(Guid serverId, Action<SteamCmdOutput> handler)
    {
        var subscribers = _subscribers.GetOrAdd(serverId, _ => []);
        lock (_sync)
        {
            subscribers.Add(handler);
        }

        return new Subscription(() =>
        {
            if (!_subscribers.TryGetValue(serverId, out var handlers))
            {
                return;
            }

            lock (_sync)
            {
                handlers.Remove(handler);
                if (handlers.Count == 0)
                {
                    _subscribers.TryRemove(serverId, out _);
                }
            }
        });
    }

    private void NotifySubscribers(Guid serverId, SteamCmdOutput output)
    {
        if (!_subscribers.TryGetValue(serverId, out var handlers))
        {
            return;
        }

        Action<SteamCmdOutput>[] snapshot;
        lock (_sync)
        {
            snapshot = handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            handler(output);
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
