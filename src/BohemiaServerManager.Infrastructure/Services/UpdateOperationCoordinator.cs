using System.Collections.Concurrent;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class UpdateOperationCoordinator
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _updates = new();

    public CancellationToken Begin(Guid serverId, CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_updates.TryAdd(serverId, linked))
        {
            return linked.Token;
        }

        linked.Dispose();
        throw new InvalidOperationException("An update is already running for this server.");
    }

    public bool Cancel(Guid serverId)
    {
        if (!_updates.TryGetValue(serverId, out var source))
        {
            return false;
        }

        source.Cancel();
        return true;
    }

    public bool IsRunning(Guid serverId) => _updates.ContainsKey(serverId);

    public void Complete(Guid serverId)
    {
        if (_updates.TryRemove(serverId, out var source))
        {
            source.Dispose();
        }
    }
}
