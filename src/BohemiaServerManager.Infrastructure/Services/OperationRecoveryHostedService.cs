using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class OperationRecoveryHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<OperationRecoveryHostedService> logger) : IHostedService
{
    private const string InterruptedMessage = "Operation interrupted because the manager stopped before it completed.";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var recoveredCount = await RecoverInterruptedOperationsAsync(dbContext, cancellationToken);
            var serverCount = await RecoverTransientServerStatesAsync(dbContext, cancellationToken);

            if (recoveredCount > 0 || serverCount > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                logger.LogWarning(
                    "Recovered {OperationCount} interrupted operation(s) and {ServerCount} transient server state(s).",
                    recoveredCount,
                    serverCount);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Operation recovery failed during startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task<int> RecoverInterruptedOperationsAsync(
        ApplicationDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var operations = await dbContext.TaskExecutions
            .Include(x => x.Stages)
            .Where(x => x.State == TaskExecutionState.Queued || x.State == TaskExecutionState.Running)
            .ToListAsync(cancellationToken);

        foreach (var operation in operations)
        {
            operation.State = TaskExecutionState.Failed;
            operation.FinishedAt = now;
            operation.ResultMessage = InterruptedMessage;

            foreach (var stage in operation.Stages)
            {
                if (stage.State == TaskExecutionState.Running)
                {
                    stage.State = TaskExecutionState.Failed;
                    stage.FinishedAt = now;
                    stage.Message = InterruptedMessage;
                    stage.FailureMessage = InterruptedMessage;
                }
                else if (stage.State == TaskExecutionState.Queued)
                {
                    stage.State = TaskExecutionState.Skipped;
                    stage.FinishedAt = now;
                    stage.Message = "Skipped because the operation was interrupted.";
                    stage.FailureMessage = "";
                }
            }

            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = operation.GameServerId,
                EventType = "OperationInterrupted",
                Severity = "Warning",
                Message = InterruptedMessage
            });
        }

        return operations.Count;
    }

    private static async Task<int> RecoverTransientServerStatesAsync(
        ApplicationDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var servers = await dbContext.GameServers
            .Where(x => x.RuntimeState == ServerRuntimeState.Updating
                || x.RuntimeState == ServerRuntimeState.Starting
                || x.RuntimeState == ServerRuntimeState.Stopping)
            .ToListAsync(cancellationToken);

        foreach (var server in servers)
        {
            var previousState = server.RuntimeState;
            server.RuntimeState = ServerRuntimeState.Stopped;
            server.LastKnownProcessId = null;
            server.StartedAt = null;

            if (previousState == ServerRuntimeState.Updating)
            {
                server.UpdateStatus = ServerUpdateStatus.Failed;
            }

            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "ServerStateRecovered",
                Severity = "Warning",
                Message = $"Recovered server from stale {previousState} state after manager startup."
            });
        }

        return servers.Count;
    }
}
