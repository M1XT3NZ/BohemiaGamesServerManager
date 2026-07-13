using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Data;

public static class CoreDataSeeder
{
    private static readonly DateTimeOffset SeedTimestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static async Task SeedGameDefinitionsAsync(ApplicationDbContext dbContext, CancellationToken cancellationToken = default)
    {
        foreach (var definition in GetGameDefinitions())
        {
            var existing = await dbContext.GameDefinitions
                .FirstOrDefaultAsync(x => x.Kind == definition.Kind && x.Branch == definition.Branch, cancellationToken);

            if (existing is null)
            {
                dbContext.GameDefinitions.Add(definition);
                continue;
            }

            existing.Name = definition.Name;
            existing.SteamServerAppId = definition.SteamServerAppId;
            existing.SteamWorkshopAppId = definition.SteamWorkshopAppId;
            existing.WindowsExecutable = definition.WindowsExecutable;
            existing.LinuxExecutable = definition.LinuxExecutable;
            existing.DefaultConfigurationFile = definition.DefaultConfigurationFile;
            existing.DefaultProfileDirectory = definition.DefaultProfileDirectory;
            existing.DefaultServerArgumentsJson = definition.DefaultServerArgumentsJson;
            existing.SupportsAnonymousSteamLogin = definition.SupportsAnonymousSteamLogin;
            existing.SupportsWorkshopMods = definition.SupportsWorkshopMods;
            existing.UsesReforgerAddons = definition.UsesReforgerAddons;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public static IReadOnlyList<GameDefinition> GetGameDefinitions() =>
    [
        new()
        {
            Id = KnownIds.Arma3Definition,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
            Kind = GameKind.Arma3,
            Branch = ReleaseBranch.Stable,
            Name = "Arma 3",
            SteamServerAppId = 233780,
            SteamWorkshopAppId = 107410,
            WindowsExecutable = "arma3server_x64.exe",
            LinuxExecutable = "arma3server_x64",
            DefaultConfigurationFile = "server.cfg",
            DefaultProfileDirectory = "profiles",
            SupportsAnonymousSteamLogin = true
        },
        new()
        {
            Id = KnownIds.ArmaReforgerDefinition,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
            Kind = GameKind.ArmaReforger,
            Branch = ReleaseBranch.Stable,
            Name = "Arma Reforger",
            SteamServerAppId = 1874900,
            SteamWorkshopAppId = 1874880,
            WindowsExecutable = "ArmaReforgerServer.exe",
            LinuxExecutable = "ArmaReforgerServer",
            DefaultConfigurationFile = "server.json",
            DefaultProfileDirectory = "profile",
            SupportsAnonymousSteamLogin = true,
            UsesReforgerAddons = true
        },
        new()
        {
            Id = KnownIds.DayZDefinition,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
            Kind = GameKind.DayZ,
            Branch = ReleaseBranch.Stable,
            Name = "DayZ",
            SteamServerAppId = 223350,
            SteamWorkshopAppId = 221100,
            WindowsExecutable = "DayZServer_x64.exe",
            LinuxExecutable = "DayZServer",
            DefaultConfigurationFile = "serverDZ.cfg",
            DefaultProfileDirectory = "profile",
            SupportsAnonymousSteamLogin = true
        },
        new()
        {
            Id = KnownIds.DayZExperimentalDefinition,
            CreatedAt = SeedTimestamp,
            UpdatedAt = SeedTimestamp,
            Kind = GameKind.DayZExperimental,
            Branch = ReleaseBranch.Experimental,
            Name = "DayZ Experimental",
            SteamServerAppId = 1042420,
            SteamWorkshopAppId = 1024020,
            WindowsExecutable = "DayZServer_x64.exe",
            LinuxExecutable = "DayZServer",
            DefaultConfigurationFile = "serverDZ.cfg",
            DefaultProfileDirectory = "profile",
            SupportsAnonymousSteamLogin = true
        }
    ];
}
