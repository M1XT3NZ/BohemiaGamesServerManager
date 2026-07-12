using System.Collections.Concurrent;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerConsoleBuffer : IServerConsoleBuffer
{
    private const int MaximumLines = 2000;
    private readonly ConcurrentDictionary<Guid, Queue<SteamCmdOutput>> _buffers = new();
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
}
