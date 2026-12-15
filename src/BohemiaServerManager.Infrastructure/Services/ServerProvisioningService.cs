using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Core.Validation;
using BohemiaServerManager.Infrastructure.Data;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerProvisioningService(
    ApplicationDbContext dbContext,
    IValidator<ServerCreateRequest> validator)
{
    public async Task<Guid> CreateAsync(ServerCreateRequest request, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        var host = await EnsureLocalHostAsync(cancellationToken);
        var definition = await dbContext.GameDefinitions
            .FirstAsync(x => x.Kind == request.GameKind && x.Branch == request.Branch, cancellationToken);

        var requestedPorts = new ServerPortSet(request.Port, request.QueryPort, request.RconPort);
        var portRuleError = GamePortRules.Validate(definition.Kind, requestedPorts);
        if (portRuleError is not null)
        {
            throw new ValidationException(portRuleError);
        }

        var hostServers = await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Where(x => x.ManagedHostId == host.Id)
            .ToListAsync(cancellationToken);
        var usedPorts = ServerPortAllocator.GetOccupiedPorts(hostServers);
        if (GamePortRules.GetOccupiedPorts(definition.Kind, requestedPorts).Any(usedPorts.Contains))
        {
            throw new ValidationException("One or more ports are already assigned to another server.");
        }

        var installationDirectory = Path.GetFullPath(request.InstallationDirectory);
        var steamCmdDirectory = Path.GetFullPath(request.SteamCmdDirectory);
        var profileDirectory = Path.GetFullPath(request.ProfileDirectory);
        var configurationDirectory = Path.GetFullPath(request.ConfigurationDirectory);

        Directory.CreateDirectory(installationDirectory);
        Directory.CreateDirectory(steamCmdDirectory);
        Directory.CreateDirectory(profileDirectory);
        Directory.CreateDirectory(configurationDirectory);

        var server = new GameServer
        {
            ManagedHostId = host.Id,
            GameDefinitionId = definition.Id,
            GameDefinition = definition,
            Name = request.Name.Trim(),
            ProfileName = request.ProfileName.Trim(),
            InstallationDirectory = installationDirectory,
            SteamCmdDirectory = steamCmdDirectory,
            ProfileDirectory = profileDirectory,
            ConfigurationDirectory = configurationDirectory,
            ConfigurationFileName = definition.DefaultConfigurationFile,
            WorkingDirectory = installationDirectory,
            ExecutablePath = Path.Combine(installationDirectory, OperatingSystem.IsWindows() ? definition.WindowsExecutable : definition.LinuxExecutable),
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
        dbContext.ServerInstallations.Add(new ServerInstallation
        {
            GameServerId = server.Id,
            RootPath = installationDirectory,
            ExecutablePath = server.ExecutablePath,
            SteamLibraryPath = Path.Combine(installationDirectory, "steamapps")
        });
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ServerCreated",
            Severity = "Information",
            Message = $"{server.Name} was created."
        });
        await WriteDefaultConfigurationAsync(server, request.Password, request.AdminPassword, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return server.Id;
    }

    private static async Task WriteDefaultConfigurationAsync(GameServer server, string? password, string? adminPassword, CancellationToken cancellationToken)
    {
        var configPath = Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);
        if (File.Exists(configPath))
        {
            return;
        }

        await File.WriteAllTextAsync(configPath, DefaultConfigurationTemplateBuilder.Build(server, password, adminPassword), cancellationToken);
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
