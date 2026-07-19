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
    private static readonly TimeSpan DiskWarningCooldown = TimeSpan.FromHours(1);
    private const double DiskWarningFreePercent = 10d;
    private const long DiskWarningFreeBytes = 5L * 1024L * 1024L * 1024L;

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
            var serverMetricRows = await dbContext.ServerMetrics
                .AsNoTracking()
                .Where(x => x.GameServerId == server.Id)
                .ToListAsync(cancellationToken);
            var previousMetric = serverMetricRows
                .OrderByDescending(x => x.ObservedAt)
                .FirstOrDefault();
            AddHealthTransitionEvents(dbContext, server, previousMetric, query.Responding, rconResponding);

            var diskStatus = GetDiskStatus(server);
            if (diskStatus is not null)
            {
                await AddDiskSpaceWarningAsync(dbContext, server, diskStatus, cancellationToken);
            }

            dbContext.ServerMetrics.Add(new ServerMetric
            {
                GameServerId = server.Id,
                CpuPercent = snapshot.CpuPercent,
                MemoryBytes = snapshot.MemoryBytes,
                ThreadCount = snapshot.ThreadCount,
                DiskUsedBytes = diskStatus?.UsedBytes ?? 0,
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

    private static void AddHealthTransitionEvents(
        ApplicationDbContext dbContext,
        GameServer server,
        ServerMetric? previousMetric,
        bool queryResponding,
        bool rconResponding)
    {
        if (previousMetric is null)
        {
            return;
        }

        if (previousMetric.QueryResponding != queryResponding)
        {
            dbContext.ServerEvents.Add(CreateHealthEvent(
                server,
                queryResponding ? "QueryHealthRestored" : "QueryHealthLost",
                queryResponding ? "Information" : "Warning",
                queryResponding
                    ? $"{server.Name} query endpoint is responding again."
                    : $"{server.Name} query endpoint is unavailable."));
        }

        if (previousMetric.RconResponding != rconResponding)
        {
            dbContext.ServerEvents.Add(CreateHealthEvent(
                server,
                rconResponding ? "RconHealthRestored" : "RconHealthLost",
                rconResponding ? "Information" : "Warning",
                rconResponding
                    ? $"{server.Name} RCON endpoint is responding again."
                    : $"{server.Name} RCON endpoint is unavailable."));
        }
    }

    private static ServerEvent CreateHealthEvent(GameServer server, string eventType, string severity, string message) =>
        new()
        {
            GameServerId = server.Id,
            EventType = eventType,
            Severity = severity,
            Message = message
        };

    private static async Task AddDiskSpaceWarningAsync(
        ApplicationDbContext dbContext,
        GameServer server,
        DiskStatus diskStatus,
        CancellationToken cancellationToken)
    {
        if (diskStatus.FreePercent >= DiskWarningFreePercent && diskStatus.FreeBytes >= DiskWarningFreeBytes)
        {
            return;
        }

        var cutoff = DateTimeOffset.UtcNow - DiskWarningCooldown;
        var diskWarningRows = await dbContext.ServerEvents
            .AsNoTracking()
            .Where(x => x.GameServerId == server.Id && x.EventType == "DiskSpaceWarning")
            .ToListAsync(cancellationToken);
        if (diskWarningRows.Any(x => x.CreatedAt >= cutoff))
        {
            return;
        }

        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "DiskSpaceWarning",
            Severity = "Warning",
            Message = $"{server.Name} disk {diskStatus.RootPath} is low on free space: {FormatByteSize(diskStatus.FreeBytes)} free ({diskStatus.FreePercent:0.#}%)."
        });
    }

    private static DiskStatus? GetDiskStatus(GameServer server)
    {
        var path = new[]
            {
                server.InstallationDirectory,
                server.ProfileDirectory,
                server.ConfigurationDirectory,
                server.SteamCmdDirectory
            }
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var rootPath = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(rootPath))
            {
                return null;
            }

            var drive = new DriveInfo(rootPath);
            if (!drive.IsReady || drive.TotalSize <= 0)
            {
                return null;
            }

            var freePercent = drive.AvailableFreeSpace / (double)drive.TotalSize * 100d;
            return new DiskStatus(rootPath, drive.TotalSize - drive.AvailableFreeSpace, drive.AvailableFreeSpace, freePercent);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string FormatByteSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    private sealed record DiskStatus(string RootPath, long UsedBytes, long FreeBytes, double FreePercent);
}
