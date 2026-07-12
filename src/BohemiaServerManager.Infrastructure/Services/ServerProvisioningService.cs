using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Validation;
using BohemiaServerManager.Infrastructure.Data;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerProvisioningService(
    ApplicationDbContext dbContext,
    IValidator<ServerCreateRequest> validator,
    BohemiaServerManager.Core.Abstractions.ISteamCredentialStore steamCredentialStore)
{
    public async Task<Guid> CreateAsync(ServerCreateRequest request, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        var host = await EnsureLocalHostAsync(cancellationToken);
        var definition = await dbContext.GameDefinitions
            .FirstAsync(x => x.Kind == request.GameKind && x.Branch == request.Branch, cancellationToken);

        var conflicts = await dbContext.GameServers
            .Where(x => x.ManagedHostId == host.Id)
            .Where(x => x.Port == request.Port || x.QueryPort == request.QueryPort || x.RconPort == request.RconPort)
            .AnyAsync(cancellationToken);

        if (conflicts)
        {
            throw new ValidationException("One or more ports are already assigned to another server.");
        }

        Directory.CreateDirectory(request.InstallationDirectory);
        Directory.CreateDirectory(request.SteamCmdDirectory);
        Directory.CreateDirectory(request.ProfileDirectory);
        Directory.CreateDirectory(request.ConfigurationDirectory);

        var server = new GameServer
        {
            ManagedHostId = host.Id,
            GameDefinitionId = definition.Id,
            Name = request.Name.Trim(),
            ProfileName = request.ProfileName.Trim(),
            InstallationDirectory = request.InstallationDirectory,
            SteamCmdDirectory = request.SteamCmdDirectory,
            ProfileDirectory = request.ProfileDirectory,
            ConfigurationDirectory = request.ConfigurationDirectory,
            ConfigurationFileName = definition.DefaultConfigurationFile,
            WorkingDirectory = request.InstallationDirectory,
            Port = request.Port,
            QueryPort = request.QueryPort,
            RconPort = request.RconPort,
            MaxPlayers = request.MaxPlayers,
            CpuAffinity = request.CpuAffinity,
            ProcessPriority = request.ProcessPriority,
            AutoRestart = request.AutoRestart,
            AutoUpdate = request.AutoUpdate,
            StartupParameters = request.StartupParameters,
            EnvironmentVariablesJson = System.Text.Json.JsonSerializer.Serialize(request.EnvironmentVariables),
            RuntimeState = ServerRuntimeState.Stopped,
            UpdateStatus = ServerUpdateStatus.Unknown
        };

        dbContext.GameServers.Add(server);
        await dbContext.SaveChangesAsync(cancellationToken);
        await steamCredentialStore.SetAsync(server.Id, request.SteamLoginName, request.SteamPassword, cancellationToken);
        return server.Id;
    }

    public async Task UpdateSteamCredentialsAsync(Guid serverId, string loginName, string? password, CancellationToken cancellationToken)
    {
        var exists = await dbContext.GameServers.AnyAsync(x => x.Id == serverId, cancellationToken);
        if (!exists)
        {
            throw new InvalidOperationException("Server was not found.");
        }

        await steamCredentialStore.SetAsync(serverId, loginName, password, cancellationToken);
    }

    private async Task<ManagedHost> EnsureLocalHostAsync(CancellationToken cancellationToken)
    {
        var host = await dbContext.ManagedHosts.FirstOrDefaultAsync(x => x.IsLocal, cancellationToken);
        if (host is not null)
        {
            return host;
        }

        host = new ManagedHost
        {
            Id = KnownIds.LocalHost,
            Name = "Local host",
            MachineName = Environment.MachineName,
            OperatingSystem = Environment.OSVersion.ToString(),
            Architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            IsLocal = true,
            IsOnline = true,
            LastSeenAt = DateTimeOffset.UtcNow
        };
        dbContext.ManagedHosts.Add(host);
        await dbContext.SaveChangesAsync(cancellationToken);
        return host;
    }
}
