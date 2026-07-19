using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Sockets;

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
        var queryService = scope.ServiceProvider.GetRequiredService<IServerQueryService>();
        var notifier = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var crashNotifications = new List<(string ServerName, string Message)>();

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
                    crashNotifications.Add((server.Name, $"{server.Name} stopped unexpectedly."));
                }

                continue;
            }

            server.RuntimeState = ServerRuntimeState.Running;
            server.LastKnownProcessId = snapshot.ProcessId;
            var query = await queryService.QueryAsync(server, cancellationToken);
            if (query.Responding)
            {
                server.CurrentPlayers = query.PlayerCount ?? 0;
                if (query.MaxPlayers is > 0)
                {
                    server.MaxPlayers = query.MaxPlayers.Value;
                }

                server.CurrentMapOrMission = query.MapOrMission;
            }
            else
            {
                server.CurrentPlayers = 0;
                server.CurrentMapOrMission = null;
            }

            var rconResponding = await ProbeTcpAsync(server.RconPort, cancellationToken);
            dbContext.ServerMetrics.Add(new ServerMetric
            {
                GameServerId = server.Id,
                CpuPercent = snapshot.CpuPercent,
                MemoryBytes = snapshot.MemoryBytes,
                ThreadCount = snapshot.ThreadCount,
                PlayerCount = server.CurrentPlayers,
                QueryResponding = query.Responding,
                RconResponding = rconResponding
            });

            await notifier.ServerChangedAsync(server.Id, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        foreach (var crash in crashNotifications)
        {
            await notifications.NotifyServerEventAsync(
                crash.ServerName,
                "CrashDetected",
                "Warning",
                crash.Message,
                cancellationToken);
        }

        await notifier.DashboardChangedAsync(cancellationToken);
    }

    private static async Task<bool> ProbeTcpAsync(int port, CancellationToken cancellationToken)
    {
        if (port <= 0)
        {
            return false;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(750));
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            return client.Connected;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
