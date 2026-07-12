using System.Text.Json;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerCommandService(
    ApplicationDbContext dbContext,
    IProcessManager processManager,
    ISteamCmdService steamCmdService,
    ISteamCredentialStore steamCredentialStore,
    IGameServerProviderRegistry providerRegistry,
    IOperationLockManager locks,
    IAuditWriter auditWriter,
    IRealtimeNotifier realtimeNotifier,
    ILogger<ServerCommandService> logger) : IServerCommandService
{
    public async Task StartAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "start", cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        if (server.RuntimeState is ServerRuntimeState.Running or ServerRuntimeState.Starting)
        {
            return;
        }

        server.RuntimeState = ServerRuntimeState.Starting;
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);

        var provider = providerRegistry.GetProvider(server.GameDefinition!.Kind);
        var arguments = provider.BuildArguments(server, server.LaunchParameters.OrderBy(x => x.SortOrder).ToArray());
        var env = JsonSerializer.Deserialize<Dictionary<string, string>>(server.EnvironmentVariablesJson) ?? [];

        var snapshot = await processManager.StartAsync(new ProcessStartRequest(
            server.Id,
            ResolveExecutable(server, provider),
            string.IsNullOrWhiteSpace(server.WorkingDirectory) ? server.InstallationDirectory : server.WorkingDirectory,
            arguments,
            env,
            server.CpuAffinity,
            server.ProcessPriority), cancellationToken);

        server.RuntimeState = ServerRuntimeState.Running;
        server.LastKnownProcessId = snapshot.ProcessId;
        server.StartedAt = DateTimeOffset.UtcNow;
        server.LastSuccessfulStartAt = DateTimeOffset.UtcNow;
        dbContext.ServerProcessRecords.Add(new ServerProcessRecord
        {
            GameServerId = server.Id,
            ProcessId = snapshot.ProcessId,
            ExecutablePath = server.ExecutablePath,
            WorkingDirectory = server.WorkingDirectory,
            CommandLineSignature = string.Join(' ', arguments),
            StartedAt = DateTimeOffset.UtcNow
        });
        await auditWriter.WriteAsync(userId, "StartServer", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
    }

    public async Task StopAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "stop", cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        if (server.RuntimeState == ServerRuntimeState.Stopped)
        {
            return;
        }

        server.RuntimeState = ServerRuntimeState.Stopping;
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);

        await processManager.StopAsync(server.Id, TimeSpan.FromSeconds(20), cancellationToken);
        server.RuntimeState = ServerRuntimeState.Stopped;
        server.LastKnownProcessId = null;
        server.LastCleanShutdownAt = DateTimeOffset.UtcNow;
        await auditWriter.WriteAsync(userId, "StopServer", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
    }

    public async Task RestartAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        await StopAsync(serverId, userId, cancellationToken);
        await StartAsync(serverId, userId, cancellationToken);
    }

    public async Task UpdateAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var provider = providerRegistry.GetProvider(server.GameDefinition!.Kind);
        var wasRunning = server.RuntimeState == ServerRuntimeState.Running;

        if (wasRunning)
        {
            await processManager.StopAsync(server.Id, TimeSpan.FromSeconds(30), cancellationToken);
        }

        server.RuntimeState = ServerRuntimeState.Updating;
        server.UpdateStatus = ServerUpdateStatus.Updating;
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);

        var steamCredentials = await steamCredentialStore.GetAsync(server.Id, cancellationToken);
        var request = new SteamCmdOperationRequest(
            server.Id,
            server.SteamCmdDirectory,
            server.GameDefinition.SteamServerAppId,
            server.InstallationDirectory,
            provider.GetBetaBranch(server.GameDefinition),
            ValidateFiles: true,
            LoginName: steamCredentials.LoginName,
            Password: steamCredentials.Password,
            AdditionalArguments: []);

        var failed = false;
        await foreach (var output in steamCmdService.InstallOrUpdateAsync(request, cancellationToken))
        {
            failed |= output.IsError && output.Line.Contains("failed", StringComparison.OrdinalIgnoreCase);
        }

        server.InstalledBuildId = await steamCmdService.TryReadInstalledBuildIdAsync(server.InstallationDirectory, server.GameDefinition.SteamServerAppId, cancellationToken);
        server.UpdateStatus = failed ? ServerUpdateStatus.Failed : ServerUpdateStatus.Current;
        server.RuntimeState = ServerRuntimeState.Stopped;
        await auditWriter.WriteAsync(userId, "UpdateServer", server.Name, failed ? "Failed" : "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (wasRunning && !failed)
        {
            await StartAsync(server.Id, userId, cancellationToken);
        }

        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
    }

    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Include(x => x.LaunchParameters)
            .FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private static string ResolveExecutable(GameServer server, IGameServerProvider provider)
    {
        if (!string.IsNullOrWhiteSpace(server.ExecutablePath))
        {
            return server.ExecutablePath;
        }

        var executable = provider.GetExecutableName(server.GameDefinition!, OperatingSystem.IsWindows());
        return Path.Combine(server.InstallationDirectory, executable);
    }
}
