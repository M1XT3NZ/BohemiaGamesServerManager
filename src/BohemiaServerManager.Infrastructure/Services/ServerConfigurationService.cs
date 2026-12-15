using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using static BohemiaServerManager.Infrastructure.Services.CfgText;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerConfigurationService(
    ApplicationDbContext dbContext,
    IReforgerWorkshopResolver? reforgerWorkshopResolver = null)
{
    public async Task<string> ReadAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var path = GetConfigurationPath(server);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : "";
    }

    public async Task<ConfigurationCommonModel> ReadCommonAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var content = await ReadAsync(serverId, cancellationToken);
        if (string.IsNullOrWhiteSpace(content))
        {
            content = DefaultConfigurationTemplateBuilder.Build(server, null, null);
        }

        if (server.GameDefinition?.Kind == GameKind.ArmaReforger)
        {
            try
            {
                var root = JsonNode.Parse(content);
                return new ConfigurationCommonModel(
                    root?["game"]?["name"]?.GetValue<string>() ?? server.Name,
                    root?["game"]?["password"]?.GetValue<string>(),
                    root?["rcon"]?["password"]?.GetValue<string>() ?? root?["game"]?["passwordAdmin"]?.GetValue<string>(),
                    root?["game"]?["maxPlayers"]?.GetValue<int>() ?? server.MaxPlayers,
                    root?["bindPort"]?.GetValue<int>() ?? server.Port,
                    root?["a2s"]?["port"]?.GetValue<int>() ?? server.QueryPort,
                    root?["rcon"]?["port"]?.GetValue<int>() ?? server.RconPort);
            }
            catch (JsonException)
            {
                return FromServer(server);
            }
        }

        return new ConfigurationCommonModel(
            ReadCfgString(content, "hostname") ?? server.Name,
            ReadCfgString(content, "password"),
            ReadCfgString(content, "passwordAdmin"),
            ReadCfgInt(content, "maxPlayers") ?? server.MaxPlayers,
            server.Port,
            ReadCfgInt(content, "steamQueryPort") ?? server.QueryPort,
            server.RconPort);
    }

    public async Task<ConfigurationValidationResult> SaveCommonAsync(
        Guid serverId,
        ConfigurationCommonModel model,
        string? userId,
        CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var content = await ReadAsync(serverId, cancellationToken);
        if (string.IsNullOrWhiteSpace(content))
        {
            content = DefaultConfigurationTemplateBuilder.Build(server, null, null);
        }

        content = server.GameDefinition?.Kind == GameKind.ArmaReforger
            ? ApplyReforgerCommon(content, model)
            : ApplyCfgCommon(content, model, server.GameDefinition?.Kind);

        return await SaveAsync(serverId, content, userId, cancellationToken);
    }

    public async Task<GameConfigurationFormModel> ReadGameFormAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var content = await ReadAsync(serverId, cancellationToken);
        if (string.IsNullOrWhiteSpace(content))
        {
            content = DefaultConfigurationTemplateBuilder.Build(server, null, null);
        }

        if (server.GameDefinition?.Kind == GameKind.Arma3)
        {
            var difficultyProfile = await Arma3ProfileDifficultyService.ReadAsync(server, cancellationToken);
            return new GameConfigurationFormModel(GameKind.Arma3, ReadArma3(content, server, difficultyProfile), null, null);
        }

        return server.GameDefinition?.Kind switch
        {
            GameKind.ArmaReforger => new GameConfigurationFormModel(GameKind.ArmaReforger, null, null, ReadReforger(content, server)),
            GameKind.DayZ => new GameConfigurationFormModel(GameKind.DayZ, null, ReadDayZ(content, server), null),
            GameKind.DayZExperimental => new GameConfigurationFormModel(GameKind.DayZExperimental, null, ReadDayZ(content, server), null),
            _ => new GameConfigurationFormModel(GameKind.Arma3, ReadArma3(content, server, null), null, null)
        };
    }

    public async Task<IReadOnlyList<ReforgerScenarioPresetModel>> GetReforgerScenarioPresetsAsync(
        Guid serverId,
        CancellationToken cancellationToken)
    {
        var server = await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Include(x => x.ModAssignments)
                .ThenInclude(x => x.ModPreset)
                    .ThenInclude(x => x!.Entries)
                        .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
            ?? throw new InvalidOperationException("Server was not found.");
        if (server.GameDefinition?.UsesReforgerAddons != true)
        {
            return [];
        }

        if (reforgerWorkshopResolver is null)
        {
            throw new InvalidOperationException("Reforger Workshop metadata resolver is not configured.");
        }

        var addonIds = server.ModAssignments
            .SelectMany(x => x.ModPreset?.Entries ?? [])
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .Select(x => x.WorkshopMod?.WorkshopId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var scenarios = new List<ReforgerScenarioPresetModel>();
        foreach (var addonId in addonIds)
        {
            scenarios.AddRange(await reforgerWorkshopResolver.ResolveScenariosAsync(addonId, cancellationToken));
        }

        return scenarios
            .DistinctBy(x => x.ScenarioId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.AddonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<ConfigurationValidationResult> SaveGameFormAsync(
        Guid serverId,
        GameConfigurationFormModel model,
        string? userId,
        CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var content = await ReadAsync(serverId, cancellationToken);
        if (string.IsNullOrWhiteSpace(content))
        {
            content = DefaultConfigurationTemplateBuilder.Build(server, null, null);
        }

        if (server.GameDefinition?.Kind == GameKind.Arma3)
        {
            var arma3 = model.Arma3 ?? throw new InvalidOperationException("Arma 3 configuration form is missing.");
            content = ApplyArma3(content, arma3);
            var result = await SaveAsync(serverId, content, userId, cancellationToken);
            if (result.IsValid)
            {
                var profilePath = await Arma3ProfileDifficultyService.SaveAsync(server, arma3.DifficultyProfile, cancellationToken);
                if (!string.IsNullOrWhiteSpace(profilePath))
                {
                    dbContext.ServerEvents.Add(new ServerEvent
                    {
                        GameServerId = server.Id,
                        EventType = "Arma3DifficultyProfileSaved",
                        Severity = "Information",
                        Message = $"Arma 3 custom difficulty profile was saved to {profilePath}."
                    });
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }

            return result;
        }

        if (server.GameDefinition?.Kind is GameKind.DayZ or GameKind.DayZExperimental)
        {
            var dayZ = model.DayZ ?? throw new InvalidOperationException("DayZ configuration form is missing.");
            var portRuleError = GamePortRules.Validate(
                server.GameDefinition.Kind,
                new ServerPortSet(server.Port, dayZ.QueryPort, dayZ.RconPort));
            if (portRuleError is not null)
            {
                return new ConfigurationValidationResult(false, [portRuleError]);
            }

            content = ApplyDayZ(content, dayZ);
            var result = await SaveAsync(serverId, content, userId, cancellationToken);
            if (result.IsValid)
            {
                await WriteDayZBattleEyeConfigAsync(server, dayZ, cancellationToken);

                // The form writes these ports into serverDZ.cfg and BEServer_x64.cfg; keep the
                // server record in step so port allocation and conflict checks see the real values.
                if (server.QueryPort != dayZ.QueryPort || server.RconPort != dayZ.RconPort)
                {
                    server.QueryPort = dayZ.QueryPort;
                    server.RconPort = dayZ.RconPort;
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }

            return result;
        }

        content = server.GameDefinition?.Kind switch
        {
            GameKind.ArmaReforger => ApplyReforger(content, model.Reforger ?? throw new InvalidOperationException("Reforger configuration form is missing.")),
            _ => ApplyArma3(content, model.Arma3 ?? throw new InvalidOperationException("Arma 3 configuration form is missing."))
        };

        return await SaveAsync(serverId, content, userId, cancellationToken);
    }

    public async Task<ConfigurationValidationResult> SaveAsync(Guid serverId, string content, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var validation = Validate(server, content);
        if (!validation.IsValid)
        {
            return validation;
        }

        Directory.CreateDirectory(server.ConfigurationDirectory);
        var path = GetConfigurationPath(server);
        if (File.Exists(path))
        {
            await CreateRevisionAsync(server, await File.ReadAllTextAsync(path, cancellationToken), "Before manual save", userId, cancellationToken);
        }

        await File.WriteAllTextAsync(path, content, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ConfigurationSaved",
            Severity = "Information",
            Message = "Configuration was saved."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return validation;
    }

    public async Task<string> ResetToDefaultAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        Directory.CreateDirectory(server.ConfigurationDirectory);
        var path = GetConfigurationPath(server);
        if (File.Exists(path))
        {
            await CreateRevisionAsync(server, await File.ReadAllTextAsync(path, cancellationToken), "Before reset to default", userId, cancellationToken);
        }

        var content = DefaultConfigurationTemplateBuilder.Build(server, null, null);
        await File.WriteAllTextAsync(path, content, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ConfigurationReset",
            Severity = "Information",
            Message = "Configuration was reset from the default template."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return content;
    }

    public async Task<IReadOnlyList<ConfigurationRevisionModel>> GetRevisionsAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var profile = await GetProfileAsync(serverId, create: false, cancellationToken);
        if (profile is null)
        {
            return [];
        }

        var revisions = await dbContext.ServerProfileRevisions
            .Where(x => x.ServerProfileId == profile.Id)
            .ToListAsync(cancellationToken);

        return revisions
            .OrderByDescending(x => x.RevisionNumber)
            .Select(x => new ConfigurationRevisionModel(x.Id, x.RevisionNumber, x.CreatedAt, x.ChangeSummary))
            .ToArray();
    }

    public async Task<string> RestoreRevisionAsync(Guid serverId, Guid revisionId, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var profile = await GetProfileAsync(serverId, create: false, cancellationToken)
            ?? throw new InvalidOperationException("No configuration revisions exist for this server.");
        var revision = await dbContext.ServerProfileRevisions
            .FirstOrDefaultAsync(x => x.Id == revisionId && x.ServerProfileId == profile.Id, cancellationToken)
            ?? throw new InvalidOperationException("Configuration revision was not found.");

        var path = GetConfigurationPath(server);
        if (File.Exists(path))
        {
            await CreateRevisionAsync(server, await File.ReadAllTextAsync(path, cancellationToken), "Before revision restore", userId, cancellationToken);
        }

        Directory.CreateDirectory(server.ConfigurationDirectory);
        await File.WriteAllTextAsync(path, revision.DataJson, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ConfigurationRestored",
            Severity = "Information",
            Message = $"Configuration revision {revision.RevisionNumber} was restored."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return revision.DataJson;
    }

    public ConfigurationValidationResult Validate(GameServer server, string content)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(content))
        {
            errors.Add("Configuration cannot be empty.");
        }

        if (server.GameDefinition?.Kind == GameKind.ArmaReforger)
        {
            try
            {
                using var _ = JsonDocument.Parse(content);
            }
            catch (JsonException ex)
            {
                errors.Add($"JSON is invalid: {ex.Message}");
            }
        }
        else
        {
            var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("//", StringComparison.Ordinal)))
            {
                if (line.Contains('=') && !line.EndsWith(";", StringComparison.Ordinal) && !line.EndsWith("{", StringComparison.Ordinal))
                {
                    errors.Add($"CFG assignment is missing ';': {line}");
                    break;
                }
            }
        }

        return new ConfigurationValidationResult(errors.Count == 0, errors);
    }

    private async Task CreateRevisionAsync(GameServer server, string content, string summary, string? userId, CancellationToken cancellationToken)
    {
        var profile = await GetProfileAsync(server.Id, create: true, cancellationToken)
            ?? throw new InvalidOperationException("Could not create configuration revision profile.");
        var revisionNumber = await dbContext.ServerProfileRevisions
            .Where(x => x.ServerProfileId == profile.Id)
            .Select(x => (int?)x.RevisionNumber)
            .MaxAsync(cancellationToken) ?? 0;

        dbContext.ServerProfileRevisions.Add(new ServerProfileRevision
        {
            ServerProfileId = profile.Id,
            RevisionNumber = revisionNumber + 1,
            DataJson = content,
            ChangeSummary = summary,
            CreatedByUserId = userId
        });
    }

    private async Task<ServerProfile?> GetProfileAsync(Guid serverId, bool create, CancellationToken cancellationToken)
    {
        var key = GetProfileKey(serverId);
        var profile = await dbContext.ServerProfiles.FirstOrDefaultAsync(x => x.Name == key && x.Kind == ProfileKind.CompleteServer, cancellationToken);
        if (profile is not null || !create)
        {
            return profile;
        }

        profile = new ServerProfile
        {
            Name = key,
            Kind = ProfileKind.CompleteServer,
            Description = "Configuration revisions"
        };
        dbContext.ServerProfiles.Add(profile);
        return profile;
    }

    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers.Include(x => x.GameDefinition).FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private static string GetConfigurationPath(GameServer server) =>
        Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);

    private static string GetProfileKey(Guid serverId) => $"configuration:{serverId:N}";

    private static ConfigurationCommonModel FromServer(GameServer server) =>
        new(server.Name, null, null, server.MaxPlayers, server.Port, server.QueryPort, server.RconPort);




}
