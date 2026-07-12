using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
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

        var requestedPorts = new[] { request.Port, request.QueryPort, request.RconPort };
        var portConflict = await dbContext.GameServers
            .Where(x => x.Id != server.Id && x.ManagedHostId == server.ManagedHostId)
            .AnyAsync(x => requestedPorts.Contains(x.Port) || requestedPorts.Contains(x.QueryPort) || requestedPorts.Contains(x.RconPort), cancellationToken);

        if (portConflict)
        {
            throw new ValidationException("One or more ports are already assigned to another server.");
        }

        var installationDirectory = Path.GetFullPath(request.InstallationDirectory);
        var steamCmdDirectory = Path.GetFullPath(request.SteamCmdDirectory);
        var profileDirectory = Path.GetFullPath(request.ProfileDirectory);
        var configurationDirectory = Path.GetFullPath(request.ConfigurationDirectory);
        var oldConfigurationPath = Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);
        var newConfigurationPath = Path.Combine(configurationDirectory, server.ConfigurationFileName);

        EnsureDirectory(installationDirectory, request.CreateMissingDirectories, "Installation directory");
        EnsureDirectory(steamCmdDirectory, request.CreateMissingDirectories, "SteamCMD directory");
        EnsureDirectory(profileDirectory, request.CreateMissingDirectories, "Profile directory");
        EnsureDirectory(configurationDirectory, request.CreateMissingDirectories, "Configuration directory");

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
