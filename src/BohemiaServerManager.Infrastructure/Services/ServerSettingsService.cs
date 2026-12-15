using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Infrastructure.Data;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerSettingsService(
    ApplicationDbContext dbContext,
    IValidator<ServerSettingsUpdateRequest> validator,
    IAuditWriter auditWriter)
{
    public async Task UpdateAsync(Guid serverId, ServerSettingsUpdateRequest request, string? userId, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        var server = await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
            ?? throw new InvalidOperationException("Server was not found.");

        if (server.RuntimeState is ServerRuntimeState.Starting or ServerRuntimeState.Stopping or ServerRuntimeState.Updating)
        {
            throw new InvalidOperationException("Server settings cannot be changed while an operation is running.");
        }

        var requestedPorts = new ServerPortSet(request.Port, request.QueryPort, request.RconPort);
        var gameKind = server.GameDefinition?.Kind;
        var portRuleError = GamePortRules.Validate(gameKind, requestedPorts);
        if (portRuleError is not null)
        {
            throw new ValidationException(portRuleError);
        }

        var otherServers = await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Where(x => x.Id != server.Id && x.ManagedHostId == server.ManagedHostId)
            .ToListAsync(cancellationToken);
        var usedPorts = ServerPortAllocator.GetOccupiedPorts(otherServers);
        if (GamePortRules.GetOccupiedPorts(gameKind, requestedPorts).Any(usedPorts.Contains))
        {
            throw new ValidationException("One or more ports are already assigned to another server.");
        }

        var installationDirectory = Path.GetFullPath(request.InstallationDirectory);
        var steamCmdDirectory = Path.GetFullPath(request.SteamCmdDirectory);
        var profileDirectory = Path.GetFullPath(request.ProfileDirectory);
        var configurationDirectory = Path.GetFullPath(request.ConfigurationDirectory);
        var customKeysDirectory = string.IsNullOrWhiteSpace(request.CustomKeysDirectory)
            ? null
            : Path.GetFullPath(request.CustomKeysDirectory);
        var oldConfigurationPath = Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);
        var newConfigurationPath = Path.Combine(configurationDirectory, server.ConfigurationFileName);

        EnsureDirectory(installationDirectory, request.CreateMissingDirectories, "Installation directory");
        EnsureDirectory(steamCmdDirectory, request.CreateMissingDirectories, "SteamCMD directory");
        EnsureDirectory(profileDirectory, request.CreateMissingDirectories, "Profile directory");
        EnsureDirectory(configurationDirectory, request.CreateMissingDirectories, "Configuration directory");
        if (customKeysDirectory is not null)
        {
            EnsureDirectory(customKeysDirectory, request.CreateMissingDirectories, "Custom keys directory");
        }

        if (!string.Equals(oldConfigurationPath, newConfigurationPath, StringComparison.OrdinalIgnoreCase)
            && File.Exists(oldConfigurationPath)
            && !File.Exists(newConfigurationPath))
        {
            File.Copy(oldConfigurationPath, newConfigurationPath);
        }

        server.Name = request.Name.Trim();
        server.ProfileName = request.ProfileName.Trim();
        server.InstallationDirectory = installationDirectory;
        server.SteamCmdDirectory = steamCmdDirectory;
        server.ProfileDirectory = profileDirectory;
        server.ConfigurationDirectory = configurationDirectory;
        server.WorkingDirectory = installationDirectory;
        server.ExecutablePath = Path.Combine(installationDirectory, OperatingSystem.IsWindows() ? server.GameDefinition!.WindowsExecutable : server.GameDefinition!.LinuxExecutable);
        server.Port = request.Port;
        server.QueryPort = request.QueryPort;
        server.RconPort = request.RconPort;
        server.MaxPlayers = request.MaxPlayers;
        server.CpuAffinity = request.CpuAffinity;
        server.ProcessPriority = request.ProcessPriority;
        server.AutoRestart = request.AutoRestart;
        server.AutoUpdate = request.AutoUpdate;
        server.ModKeySyncMode = request.ModKeySyncMode;
        server.CustomKeysDirectory = customKeysDirectory;
        server.StartupParameters = request.StartupParameters;

        var installation = await dbContext.ServerInstallations.FirstOrDefaultAsync(x => x.GameServerId == server.Id, cancellationToken);
        if (installation is null)
        {
            dbContext.ServerInstallations.Add(new ServerInstallation
            {
                GameServerId = server.Id,
                RootPath = installationDirectory,
                ExecutablePath = server.ExecutablePath,
                SteamLibraryPath = Path.Combine(installationDirectory, "steamapps"),
                InstalledBuildId = server.InstalledBuildId
            });
        }
        else
        {
            installation.RootPath = installationDirectory;
            installation.ExecutablePath = server.ExecutablePath;
            installation.SteamLibraryPath = Path.Combine(installationDirectory, "steamapps");
            installation.InstalledBuildId = server.InstalledBuildId;
        }

        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "SettingsUpdated",
            Severity = "Information",
            Message = "Server settings were updated."
        });
        await auditWriter.WriteAsync(userId, "UpdateServerSettings", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UseGlobalSteamCmdDirectoryAsync(Guid serverId, string globalSteamCmdDirectory, string? userId, CancellationToken cancellationToken)
    {
        var server = await dbContext.GameServers.FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
            ?? throw new InvalidOperationException("Server was not found.");

        if (server.RuntimeState is ServerRuntimeState.Starting or ServerRuntimeState.Stopping or ServerRuntimeState.Updating)
        {
            throw new InvalidOperationException("SteamCMD folder cannot be changed while an operation is running.");
        }

        var fullPath = Path.GetFullPath(globalSteamCmdDirectory);
        Directory.CreateDirectory(fullPath);
        if (string.Equals(Path.GetFullPath(server.SteamCmdDirectory), fullPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var previousPath = server.SteamCmdDirectory;
        server.SteamCmdDirectory = fullPath;
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "SteamCmdDirectoryChanged",
            Severity = "Information",
            Message = $"SteamCMD folder changed from {previousPath} to {fullPath}."
        });
        await auditWriter.WriteAsync(userId, "UseGlobalSteamCmdDirectory", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> UseGlobalSteamCmdDirectoryForAllAsync(string globalSteamCmdDirectory, string? userId, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(globalSteamCmdDirectory);
        Directory.CreateDirectory(fullPath);
        var servers = await dbContext.GameServers
            .Where(x => x.RuntimeState != ServerRuntimeState.Starting
                && x.RuntimeState != ServerRuntimeState.Stopping
                && x.RuntimeState != ServerRuntimeState.Updating)
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var server in servers)
        {
            if (string.Equals(Path.GetFullPath(server.SteamCmdDirectory), fullPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var previousPath = server.SteamCmdDirectory;
            server.SteamCmdDirectory = fullPath;
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "SteamCmdDirectoryChanged",
                Severity = "Information",
                Message = $"SteamCMD folder changed from {previousPath} to {fullPath}."
            });
            changed++;
        }

        if (changed > 0)
        {
            await auditWriter.WriteAsync(userId, "UseGlobalSteamCmdDirectoryForAll", "Servers", $"Updated {changed} server(s)", cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return changed;
    }

    private static void EnsureDirectory(string path, bool createMissing, string label)
    {
        if (Directory.Exists(path))
        {
            return;
        }

        if (!createMissing)
        {
            throw new ValidationException($"{label} does not exist: {path}");
        }

        Directory.CreateDirectory(path);
    }
}
