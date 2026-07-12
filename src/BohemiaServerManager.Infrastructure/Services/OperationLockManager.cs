using System.Collections.Concurrent;
using BohemiaServerManager.Core.Abstractions;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class OperationLockManager : IOperationLockManager
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public async Task<IDisposable> AcquireServerLockAsync(Guid serverId, string operationName, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(serverId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        return new Releaser(gate);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }
}
