using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerReadinessService(
    ApplicationDbContext dbContext,
    ServerConfigurationService configurationService)
{
    public async Task<IReadOnlyList<ServerReadinessItem>> GetAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
            ?? throw new InvalidOperationException("Server was not found.");

        var items = new List<ServerReadinessItem>();
        var configPath = Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);

        items.Add(Check("Installation folder", Directory.Exists(server.InstallationDirectory), server.InstallationDirectory));
        items.Add(Check("Working folder", Directory.Exists(string.IsNullOrWhiteSpace(server.WorkingDirectory) ? server.InstallationDirectory : server.WorkingDirectory), string.IsNullOrWhiteSpace(server.WorkingDirectory) ? server.InstallationDirectory : server.WorkingDirectory));
        items.Add(Check("Profile folder", Directory.Exists(server.ProfileDirectory), server.ProfileDirectory));
        items.Add(Check("Configuration folder", Directory.Exists(server.ConfigurationDirectory), server.ConfigurationDirectory));
        items.Add(Check("Configuration file", File.Exists(configPath), configPath));
        items.Add(Check("Server executable", File.Exists(server.ExecutablePath), server.ExecutablePath));

        if (File.Exists(configPath))
        {
            var validation = configurationService.Validate(server, await File.ReadAllTextAsync(configPath, cancellationToken));
            items.Add(new ServerReadinessItem("Configuration validation", validation.IsValid, validation.IsValid ? "Configuration looks valid." : string.Join(" ", validation.Errors)));
        }

        var ports = new[] { server.Port, server.QueryPort, server.RconPort };
        var conflict = await dbContext.GameServers
            .Where(x => x.Id != server.Id && x.ManagedHostId == server.ManagedHostId)
            .AnyAsync(x => ports.Contains(x.Port) || ports.Contains(x.QueryPort) || ports.Contains(x.RconPort), cancellationToken);
        items.Add(new ServerReadinessItem("Port conflicts", !conflict, conflict ? "One or more ports conflict with another managed server." : "No managed server port conflicts found."));

        return items;
    }

    private static ServerReadinessItem Check(string name, bool ready, string detail) =>
        new(name, ready, ready ? detail : $"Missing or inaccessible: {detail}");
}
