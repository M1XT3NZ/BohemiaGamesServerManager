using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class DashboardService(ApplicationDbContext dbContext) : IDashboardService
{
    public async Task<DashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        var servers = await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Include(x => x.LaunchParameters)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

        var serverIds = servers.Select(x => x.Id).ToArray();
        var metrics = await dbContext.ServerMetrics
            .Where(x => serverIds.Contains(x.GameServerId))
            .ToListAsync(cancellationToken);

        var latestMetrics = metrics
            .GroupBy(x => x.GameServerId)
            .ToDictionary(
                x => x.Key,
                x => x.OrderByDescending(m => m.ObservedAt).First());

        var cards = servers.Select(server =>
        {
            latestMetrics.TryGetValue(server.Id, out var metric);
            return new ServerCardModel(
                server.Id,
                server.Name,
                server.GameDefinition?.Name ?? "Unknown",
                server.GameDefinition?.Branch ?? ReleaseBranch.Stable,
                server.RuntimeState,
                server.CurrentPlayers,
                server.MaxPlayers,
                server.CurrentMapOrMission,
                server.LastKnownProcessId,
                metric?.CpuPercent ?? 0,
                metric?.MemoryBytes ?? 0,
                server.RuntimeState == ServerRuntimeState.Running && server.StartedAt is not null
                    ? DateTimeOffset.UtcNow - server.StartedAt.Value
                    : null,
                server.InstalledBuildId,
                server.AvailableBuildId,
                0,
                server.UpdateStatus,
                false);
        }).ToArray();

        var eventRows = await dbContext.ServerEvents.ToListAsync(cancellationToken);
        var recentEvents = eventRows
            .OrderByDescending(x => x.CreatedAt)
            .Take(8)
            .Select(x => x.Message)
            .ToList();

        return new DashboardSnapshot(
            servers.Count,
            servers.Count(x => x.RuntimeState == ServerRuntimeState.Running),
            servers.Count(x => x.RuntimeState == ServerRuntimeState.Stopped),
            servers.Count(x => x.RuntimeState == ServerRuntimeState.Updating),
            servers.Count(x => x.UpdateStatus == ServerUpdateStatus.Pending),
            servers.Sum(x => x.CurrentPlayers),
            cards.Any() ? cards.Average(x => x.CpuPercent) : 0,
            0,
            0,
            cards,
            recentEvents);
    }
}
