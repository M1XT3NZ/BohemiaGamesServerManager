using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerMonitoringService(
    IServiceScopeFactory scopeFactory,
    ILogger<ServerMonitoringService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SampleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Server monitoring iteration failed.");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task SampleAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var processManager = scope.ServiceProvider.GetRequiredService<IProcessManager>();
        var notifier = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();

        var servers = await dbContext.GameServers.ToListAsync(cancellationToken);
        foreach (var server in servers)
        {
            var snapshot = await processManager.GetSnapshotAsync(server, cancellationToken);
            if (snapshot is null || !snapshot.IsRunning)
            {
                if (server.RuntimeState == ServerRuntimeState.Running)
                {
                    server.RuntimeState = ServerRuntimeState.Crashed;
                    server.LastCrashAt = DateTimeOffset.UtcNow;
                    server.StartedAt = null;
                    server.LastKnownProcessId = null;
                    dbContext.ServerEvents.Add(new ServerEvent
                    {
                        GameServerId = server.Id,
                        EventType = "CrashDetected",
                        Severity = "Warning",
                        Message = $"{server.Name} stopped unexpectedly."
                    });
                }

                continue;
            }

            server.RuntimeState = ServerRuntimeState.Running;
            server.LastKnownProcessId = snapshot.ProcessId;
            dbContext.ServerMetrics.Add(new ServerMetric
            {
                GameServerId = server.Id,
                CpuPercent = snapshot.CpuPercent,
                MemoryBytes = snapshot.MemoryBytes,
                ThreadCount = snapshot.ThreadCount,
                PlayerCount = server.CurrentPlayers
            });

            await notifier.ServerChangedAsync(server.Id, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await notifier.DashboardChangedAsync(cancellationToken);
    }
}
