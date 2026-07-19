using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerConfigurationService(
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
            var profileContent = await ReadArma3ProfileAsync(server, cancellationToken);
            return new GameConfigurationFormModel(GameKind.Arma3, ReadArma3(content, server, profileContent), null, null);
        }

        return server.GameDefinition?.Kind switch
        {
            GameKind.ArmaReforger => new GameConfigurationFormModel(GameKind.ArmaReforger, null, null, ReadReforger(content, server)),
            GameKind.DayZ => new GameConfigurationFormModel(GameKind.DayZ, null, ReadDayZ(content, server), null),
            GameKind.DayZExperimental => new GameConfigurationFormModel(GameKind.DayZExperimental, null, ReadDayZ(content, server), null),
            _ => new GameConfigurationFormModel(GameKind.Arma3, ReadArma3(content, server, ""), null, null)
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
                await SaveArma3ProfileDifficultyAsync(server, arma3.DifficultyProfile, userId, cancellationToken);
            }

            return result;
        }

        content = server.GameDefinition?.Kind switch
        {
            GameKind.ArmaReforger => ApplyReforger(content, model.Reforger ?? throw new InvalidOperationException("Reforger configuration form is missing.")),
            GameKind.DayZ or GameKind.DayZExperimental => ApplyDayZ(content, model.DayZ ?? throw new InvalidOperationException("DayZ configuration form is missing.")),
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

    private async Task SaveArma3ProfileDifficultyAsync(
        GameServer server,
        Arma3DifficultyProfileModel? difficultyProfile,
        string? userId,
        CancellationToken cancellationToken)
    {
        if (difficultyProfile?.ManageProfileDifficulty != true)
        {
            return;
        }

        var path = GetArma3ProfilePath(server);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? server.ProfileDirectory);
        var content = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : "";
        var updated = ReplaceArma3DifficultyPresets(content, difficultyProfile);
        await File.WriteAllTextAsync(path, updated, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "Arma3DifficultyProfileSaved",
            Severity = "Information",
            Message = $"Arma 3 custom difficulty profile was saved to {path}."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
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

    private static string? ReadCfgString(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\s*=\s*""?([^"";]*)""?\s*;", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static int? ReadCfgInt(string content, string key)
    {
        var value = ReadCfgString(content, key);
        return int.TryParse(value, out var parsed) ? parsed : null;
    }

    private static double? ReadCfgDouble(string content, string key)
    {
        var value = ReadCfgString(content, key);
        return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static bool? ReadCfgBool(string content, string key)
    {
        var value = ReadCfgString(content, key);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" => true,
            "0" or "false" or "no" => false,
            _ => null
        };
    }

    private static string? ReadCfgArrayFirstString(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\[\]\s*=\s*\{{(?<body>.*?)\}}\s*;", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var item = Regex.Match(match.Groups["body"].Value, @"""(?<value>(?:\\""|[^""])*)""", RegexOptions.Singleline);
        return item.Success ? item.Groups["value"].Value.Replace("\\\"", "\"", StringComparison.Ordinal) : null;
    }

    private static IReadOnlyList<string> ReadCfgArrayStrings(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\[\]\s*=\s*\{{(?<body>.*?)\}}\s*;", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return [];
        }

        return Regex.Matches(match.Groups["body"].Value, @"""(?<value>(?:\\""|[^""])*)""", RegexOptions.Singleline)
            .Select(x => x.Groups["value"].Value.Replace("\\\"", "\"", StringComparison.Ordinal))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToArray();
    }

    private static string ToCsv(IEnumerable<string> values) =>
        string.Join(", ", values.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static string? ReadMissionTemplate(string content)
    {
        var match = Regex.Match(content, @"template\s*=\s*""?(?<value>[^"";]+)""?\s*;", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        return match.Success ? match.Groups["value"].Value.Trim() : null;
    }

    private static string ReadMissionClassName(string content)
    {
        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            return "Mission1";
        }

        var body = content.Substring(missionsBlock.BodyStart, missionsBlock.BodyEnd - missionsBlock.BodyStart);
        var match = Regex.Match(body, @"\bclass\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["name"].Value : "Mission1";
    }

    private static string ReadMissionParameters(string content)
    {
        if (!TryFindFirstMissionBlock(content, out var missionBlock))
        {
            return "";
        }

        var missionBody = content.Substring(missionBlock.BodyStart, missionBlock.BodyEnd - missionBlock.BodyStart);
        if (!TryFindClassBlock(missionBody, "Params", out var paramsBlock))
        {
            return "";
        }

        var parameters = missionBody.Substring(paramsBlock.BodyStart, paramsBlock.BodyEnd - paramsBlock.BodyStart);
        return TrimCommonIndent(parameters).Trim();
    }

    private static IReadOnlyList<Arma3MissionConfigurationModel> ReadArma3Missions(string content)
    {
        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            var legacyTemplate = ReadMissionTemplate(content);
            return string.IsNullOrWhiteSpace(legacyTemplate)
                ? []
                : [new Arma3MissionConfigurationModel("Mission1", legacyTemplate, ReadCfgString(content, "difficulty") ?? "Regular", "")];
        }

        var missions = new List<Arma3MissionConfigurationModel>();
        foreach (var missionBlock in GetChildClassBlocks(content, missionsBlock))
        {
            var missionBody = content.Substring(missionBlock.BodyStart, missionBlock.BodyEnd - missionBlock.BodyStart);
            var template = ReadCfgString(missionBody, "template");
            if (string.IsNullOrWhiteSpace(template))
            {
                continue;
            }

            var parameters = "";
            if (TryFindClassBlock(missionBody, "Params", out var paramsBlock))
            {
                parameters = TrimCommonIndent(missionBody.Substring(paramsBlock.BodyStart, paramsBlock.BodyEnd - paramsBlock.BodyStart)).Trim();
            }

            missions.Add(new Arma3MissionConfigurationModel(
                missionBlock.Name,
                template,
                ReadCfgString(missionBody, "difficulty") ?? "Regular",
                parameters));
        }

        return missions;
    }

    private static Arma3DifficultyProfileModel ReadArma3DifficultyProfile(string content)
    {
        var defaults = DefaultArma3DifficultyProfile(manage: false);
        if (string.IsNullOrWhiteSpace(content) || !TryFindClassBlock(content, "DifficultyPresets", out var presetsBlock))
        {
            return defaults;
        }

        var presetsBody = content.Substring(presetsBlock.BodyStart, presetsBlock.BodyEnd - presetsBlock.BodyStart);
        if (!TryFindClassBlock(presetsBody, "CustomDifficulty", out var customBlock))
        {
            return defaults with { ManageProfileDifficulty = true };
        }

        var customBody = presetsBody.Substring(customBlock.BodyStart, customBlock.BodyEnd - customBlock.BodyStart);
        var options = "";
        if (TryFindClassBlock(customBody, "Options", out var optionsBlock))
        {
            options = customBody.Substring(optionsBlock.BodyStart, optionsBlock.BodyEnd - optionsBlock.BodyStart);
        }

        var customAi = "";
        if (TryFindClassBlock(customBody, "CustomAILevel", out var customAiBlock))
        {
            customAi = customBody.Substring(customAiBlock.BodyStart, customAiBlock.BodyEnd - customAiBlock.BodyStart);
        }

        return new Arma3DifficultyProfileModel(
            ManageProfileDifficulty: true,
            AiLevelPreset: ReadCfgInt(customBody, "aiLevelPreset") ?? defaults.AiLevelPreset,
            SkillAI: ReadCfgDouble(customAi, "skillAI") ?? defaults.SkillAI,
            PrecisionAI: ReadCfgDouble(customAi, "precisionAI") ?? defaults.PrecisionAI,
            ReducedDamage: ReadCfgBool(options, "reducedDamage") ?? defaults.ReducedDamage,
            GroupIndicators: ReadCfgBool(options, "groupIndicators") ?? defaults.GroupIndicators,
            FriendlyTags: ReadCfgBool(options, "friendlyTags") ?? defaults.FriendlyTags,
            EnemyTags: ReadCfgBool(options, "enemyTags") ?? defaults.EnemyTags,
            DetectedMines: ReadCfgBool(options, "detectedMines") ?? defaults.DetectedMines,
            Commands: ReadCfgBool(options, "commands") ?? defaults.Commands,
            Waypoints: ReadCfgBool(options, "waypoints") ?? defaults.Waypoints,
            WeaponInfo: ReadCfgBool(options, "weaponInfo") ?? defaults.WeaponInfo,
            StanceIndicator: ReadCfgBool(options, "stanceIndicator") ?? defaults.StanceIndicator,
            StaminaBar: ReadCfgBool(options, "staminaBar") ?? defaults.StaminaBar,
            WeaponCrosshair: ReadCfgBool(options, "weaponCrosshair") ?? defaults.WeaponCrosshair,
            VisionAid: ReadCfgBool(options, "visionAid") ?? defaults.VisionAid,
            ThirdPersonView: ReadCfgBool(options, "thirdPersonView") ?? defaults.ThirdPersonView,
            CameraShake: ReadCfgBool(options, "cameraShake") ?? defaults.CameraShake,
            ScoreTable: ReadCfgBool(options, "scoreTable") ?? defaults.ScoreTable,
            DeathMessages: ReadCfgBool(options, "deathMessages") ?? defaults.DeathMessages,
            VonID: ReadCfgBool(options, "vonID") ?? defaults.VonID,
            MapContent: ReadCfgBool(options, "mapContent") ?? defaults.MapContent,
            AutoReport: ReadCfgBool(options, "autoReport") ?? defaults.AutoReport,
            MultipleSaves: ReadCfgBool(options, "multipleSaves") ?? defaults.MultipleSaves);
    }

    private static Arma3DifficultyProfileModel DefaultArma3DifficultyProfile(bool manage) =>
        new(
            ManageProfileDifficulty: manage,
            AiLevelPreset: 3,
            SkillAI: 0.5,
            PrecisionAI: 0.5,
            ReducedDamage: false,
            GroupIndicators: true,
            FriendlyTags: true,
            EnemyTags: false,
            DetectedMines: true,
            Commands: true,
            Waypoints: true,
            WeaponInfo: true,
            StanceIndicator: true,
            StaminaBar: true,
            WeaponCrosshair: false,
            VisionAid: false,
            ThirdPersonView: true,
            CameraShake: true,
            ScoreTable: true,
            DeathMessages: true,
            VonID: true,
            MapContent: false,
            AutoReport: false,
            MultipleSaves: true);

    private static string ApplyCfgCommon(string content, ConfigurationCommonModel model, GameKind? gameKind)
    {
        content = ReplaceCfgAssignment(content, "hostname", QuoteCfg(model.ServerName));
        content = ReplaceCfgAssignment(content, "password", QuoteCfg(model.Password));
        content = ReplaceCfgAssignment(content, "passwordAdmin", QuoteCfg(model.AdminPassword));
        content = ReplaceCfgAssignment(content, "maxPlayers", model.MaxPlayers.ToString());
        if (gameKind is GameKind.DayZ or GameKind.DayZExperimental)
        {
            content = ReplaceCfgAssignment(content, "steamQueryPort", model.QueryPort.ToString());
        }

        return content;
    }

    private static Arma3ConfigurationModel ReadArma3(string content, GameServer server, string profileContent)
    {
        var missions = ReadArma3Missions(content);
        var primaryMission = missions.FirstOrDefault();

        return new Arma3ConfigurationModel(
            ReadCfgString(content, "hostname") ?? server.Name,
            ReadCfgString(content, "password"),
            ReadCfgString(content, "passwordAdmin"),
            ReadCfgString(content, "serverCommandPassword"),
            ReadCfgInt(content, "maxPlayers") ?? server.MaxPlayers,
            ReadCfgBool(content, "persistent") ?? true,
            ReadCfgBool(content, "BattlEye") ?? true,
            ReadCfgInt(content, "verifySignatures") ?? 2,
            ReadCfgInt(content, "allowedFilePatching") ?? 0,
            ReadCfgBool(content, "kickDuplicate") ?? true,
            ReadCfgBool(content, "loopback") ?? false,
            ReadCfgBool(content, "upnp") ?? false,
            ReadCfgBool(content, "drawingInMap") ?? true,
            ReadCfgBool(content, "disableRemoteSensors") ?? false,
            ReadCfgBool(content, "netlog") ?? false,
            ReadCfgBool(content, "statisticsEnabled") ?? true,
            ReadCfgInt(content, "voteMissionPlayers") ?? 1,
            ReadCfgDouble(content, "voteThreshold") ?? 0.33,
            ReadCfgInt(content, "votingTimeOut") ?? 60,
            ReadCfgInt(content, "roleTimeOut") ?? 90,
            ReadCfgInt(content, "briefingTimeOut") ?? 60,
            ReadCfgInt(content, "debriefingTimeOut") ?? 45,
            ReadCfgInt(content, "lobbyIdleTimeout") ?? 300,
            !(ReadCfgBool(content, "disableVoN") ?? false),
            ReadCfgInt(content, "vonCodecQuality") ?? 20,
            ReadCfgArrayFirstString(content, "motd") ?? $"Welcome to {server.Name}",
            ReadCfgInt(content, "motdInterval") ?? 5,
            primaryMission?.Difficulty ?? ReadCfgString(content, "difficulty") ?? "",
            primaryMission?.Template ?? ReadMissionTemplate(content) ?? "",
            ToCsv(ReadCfgArrayStrings(content, "missionWhitelist")),
            ToCsv(ReadCfgArrayStrings(content, "admins")),
            ToCsv(ReadCfgArrayStrings(content, "headlessClients")),
            ToCsv(ReadCfgArrayStrings(content, "localClient")),
            ReadCfgInt(content, "maxPing") ?? 0,
            ReadCfgInt(content, "maxDesync") ?? 0,
            ReadCfgInt(content, "maxPacketLoss") ?? 0,
            ReadCfgInt(content, "disconnectTimeout") ?? 5,
            ToCsv(ReadCfgArrayStrings(content, "allowedLoadFileExtensions")),
            ToCsv(ReadCfgArrayStrings(content, "allowedPreprocessFileExtensions")),
            ToCsv(ReadCfgArrayStrings(content, "allowedHTMLLoadExtensions")),
            ToCsv(ReadCfgArrayStrings(content, "allowedHTMLLoadURIs")),
            ToCsv(ReadCfgArrayStrings(content, "filePatchingExceptions")),
            primaryMission?.ClassName ?? ReadMissionClassName(content),
            primaryMission?.Parameters ?? ReadMissionParameters(content),
            missions,
            ReadArma3DifficultyProfile(profileContent));
    }

    private static DayZConfigurationModel ReadDayZ(string content, GameServer server) =>
        new(
            ReadCfgString(content, "hostname") ?? server.Name,
            ReadCfgString(content, "password"),
            ReadCfgString(content, "passwordAdmin"),
            ReadCfgInt(content, "maxPlayers") ?? server.MaxPlayers,
            ReadCfgInt(content, "steamQueryPort") ?? server.QueryPort,
            ReadCfgInt(content, "verifySignatures") ?? 2,
            ReadCfgBool(content, "forceSameBuild") ?? true,
            !(ReadCfgBool(content, "disableVoN") ?? false),
            ReadCfgInt(content, "vonCodecQuality") ?? 20,
            !(ReadCfgBool(content, "disable3rdPerson") ?? false),
            !(ReadCfgBool(content, "disableCrosshair") ?? false),
            ReadCfgString(content, "serverTime") ?? "SystemTime",
            ReadCfgDouble(content, "serverTimeAcceleration") ?? 1,
            ReadCfgDouble(content, "serverNightTimeAcceleration") ?? 1,
            ReadCfgBool(content, "serverTimePersistent") ?? false,
            ReadCfgInt(content, "loginQueueConcurrentPlayers") ?? 5,
            ReadCfgInt(content, "loginQueueMaxPlayers") ?? 500,
            ReadCfgInt(content, "instanceId") ?? 1,
            ReadCfgBool(content, "storageAutoFix") ?? true,
            ReadMissionTemplate(content) ?? "dayzOffline.chernarusplus");

    private static ReforgerConfigurationModel ReadReforger(string content, GameServer server)
    {
        try
        {
            var root = JsonNode.Parse(content)?.AsObject() ?? new JsonObject();
            var game = root["game"] as JsonObject ?? new JsonObject();
            var a2s = root["a2s"] as JsonObject ?? new JsonObject();
            var rcon = root["rcon"] as JsonObject ?? new JsonObject();
            var platforms = game["supportedGameClientTypes"]?.AsArray()
                .Select(x => x?.GetValue<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x));

            return new ReforgerConfigurationModel(
                game["name"]?.GetValue<string>() ?? server.Name,
                game["password"]?.GetValue<string>(),
                rcon["password"]?.GetValue<string>() ?? game["passwordAdmin"]?.GetValue<string>(),
                game["maxPlayers"]?.GetValue<int>() ?? server.MaxPlayers,
                root["bindAddress"]?.GetValue<string>() ?? "0.0.0.0",
                root["bindPort"]?.GetValue<int>() ?? server.Port,
                root["publicAddress"]?.GetValue<string>() ?? "",
                root["publicPort"]?.GetValue<int>() ?? server.Port,
                a2s["address"]?.GetValue<string>() ?? "0.0.0.0",
                a2s["port"]?.GetValue<int>() ?? server.QueryPort,
                rcon["address"]?.GetValue<string>() ?? "0.0.0.0",
                rcon["port"]?.GetValue<int>() ?? server.RconPort,
                rcon["maxClients"]?.GetValue<int>() ?? 1,
                game["scenarioId"]?.GetValue<string>() ?? "{59AD59368755F41A}Missions/21_GM_Eden.conf",
                game["visible"]?.GetValue<bool>() ?? true,
                string.Join(", ", platforms ?? ["PLATFORM_PC"]));
        }
        catch (JsonException)
        {
            return new ReforgerConfigurationModel(
                server.Name,
                null,
                null,
                server.MaxPlayers,
                "0.0.0.0",
                server.Port,
                "",
                server.Port,
                "0.0.0.0",
                server.QueryPort,
                "0.0.0.0",
                server.RconPort,
                1,
                "{59AD59368755F41A}Missions/21_GM_Eden.conf",
                true,
                "PLATFORM_PC");
        }
    }

    private static string ApplyArma3(string content, Arma3ConfigurationModel model)
    {
        content = ReplaceCfgAssignment(content, "hostname", QuoteCfg(model.ServerName));
        content = ReplaceCfgAssignment(content, "password", QuoteCfg(model.Password));
        content = ReplaceCfgAssignment(content, "passwordAdmin", QuoteCfg(model.AdminPassword));
        content = ReplaceCfgAssignment(content, "serverCommandPassword", QuoteCfg(model.ServerCommandPassword));
        content = ReplaceCfgAssignment(content, "maxPlayers", model.MaxPlayers.ToString());
        content = ReplaceCfgAssignment(content, "persistent", ToCfgBool(model.Persistent));
        content = ReplaceCfgAssignment(content, "BattlEye", ToCfgBool(model.BattleEye));
        content = ReplaceCfgAssignment(content, "verifySignatures", model.VerifySignatures.ToString());
        content = ReplaceCfgAssignment(content, "allowedFilePatching", model.AllowedFilePatching.ToString());
        content = ReplaceCfgAssignment(content, "kickDuplicate", ToCfgBool(model.KickDuplicate));
        content = ReplaceCfgAssignment(content, "loopback", ToCfgBool(model.Loopback));
        content = ReplaceCfgAssignment(content, "upnp", ToCfgBool(model.Upnp));
        content = ReplaceCfgAssignment(content, "drawingInMap", ToCfgBool(model.DrawingInMap));
        content = ReplaceCfgAssignment(content, "disableRemoteSensors", ToCfgBool(model.DisableRemoteSensors));
        content = ReplaceCfgAssignment(content, "netlog", ToCfgBool(model.Netlog));
        content = ReplaceCfgAssignment(content, "statisticsEnabled", ToCfgBool(model.StatisticsEnabled));
        content = ReplaceCfgAssignment(content, "voteMissionPlayers", model.VoteMissionPlayers.ToString());
        content = ReplaceCfgAssignment(content, "voteThreshold", model.VoteThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture));
        content = ReplaceCfgAssignment(content, "votingTimeOut", model.VotingTimeout.ToString());
        content = ReplaceCfgAssignment(content, "roleTimeOut", model.RoleTimeout.ToString());
        content = ReplaceCfgAssignment(content, "briefingTimeOut", model.BriefingTimeout.ToString());
        content = ReplaceCfgAssignment(content, "debriefingTimeOut", model.DebriefingTimeout.ToString());
        content = ReplaceCfgAssignment(content, "lobbyIdleTimeout", model.LobbyIdleTimeout.ToString());
        content = ReplaceCfgAssignment(content, "disableVoN", ToCfgBool(!model.VonEnabled));
        content = ReplaceCfgAssignment(content, "vonCodecQuality", model.VonCodecQuality.ToString());
        content = ReplaceCfgArray(content, "motd", [model.MotdText]);
        content = ReplaceCfgAssignment(content, "motdInterval", model.MotdInterval.ToString());
        content = ReplaceCsvArray(content, "missionWhitelist", model.MissionWhitelistCsv);
        content = ReplaceCsvArray(content, "admins", model.AdminsCsv);
        content = ReplaceCsvArray(content, "headlessClients", model.HeadlessClientsCsv);
        content = ReplaceCsvArray(content, "localClient", model.LocalClientsCsv);
        content = ReplaceOptionalCfgInt(content, "maxPing", model.MaxPing);
        content = ReplaceOptionalCfgInt(content, "maxDesync", model.MaxDesync);
        content = ReplaceOptionalCfgInt(content, "maxPacketLoss", model.MaxPacketLoss);
        content = ReplaceCfgAssignment(content, "disconnectTimeout", model.DisconnectTimeout.ToString());
        content = ReplaceCsvArray(content, "allowedLoadFileExtensions", model.AllowedLoadFileExtensionsCsv);
        content = ReplaceCsvArray(content, "allowedPreprocessFileExtensions", model.AllowedPreprocessFileExtensionsCsv);
        content = ReplaceCsvArray(content, "allowedHTMLLoadExtensions", model.AllowedHtmlLoadExtensionsCsv);
        content = ReplaceCsvArray(content, "allowedHTMLLoadURIs", model.AllowedHtmlLoadUrisCsv);
        content = ReplaceCsvArray(content, "filePatchingExceptions", model.FilePatchingExceptionsCsv);
        return ReplaceArma3Missions(content, model);
    }

    private static string ApplyDayZ(string content, DayZConfigurationModel model)
    {
        content = ReplaceCfgAssignment(content, "hostname", QuoteCfg(model.ServerName));
        content = ReplaceCfgAssignment(content, "password", QuoteCfg(model.Password));
        content = ReplaceCfgAssignment(content, "passwordAdmin", QuoteCfg(model.AdminPassword));
        content = ReplaceCfgAssignment(content, "maxPlayers", model.MaxPlayers.ToString());
        content = ReplaceCfgAssignment(content, "steamQueryPort", model.QueryPort.ToString());
        content = ReplaceCfgAssignment(content, "verifySignatures", model.VerifySignatures.ToString());
        content = ReplaceCfgAssignment(content, "forceSameBuild", ToCfgBool(model.ForceSameBuild));
        content = ReplaceCfgAssignment(content, "disableVoN", ToCfgBool(!model.VonEnabled));
        content = ReplaceCfgAssignment(content, "vonCodecQuality", model.VonCodecQuality.ToString());
        content = ReplaceCfgAssignment(content, "disable3rdPerson", ToCfgBool(!model.ThirdPersonEnabled));
        content = ReplaceCfgAssignment(content, "disableCrosshair", ToCfgBool(!model.CrosshairEnabled));
        content = ReplaceCfgAssignment(content, "serverTime", QuoteCfg(model.ServerTime));
        content = ReplaceCfgAssignment(content, "serverTimeAcceleration", model.ServerTimeAcceleration.ToString(System.Globalization.CultureInfo.InvariantCulture));
        content = ReplaceCfgAssignment(content, "serverNightTimeAcceleration", model.ServerNightTimeAcceleration.ToString(System.Globalization.CultureInfo.InvariantCulture));
        content = ReplaceCfgAssignment(content, "serverTimePersistent", ToCfgBool(model.ServerTimePersistent));
        content = ReplaceCfgAssignment(content, "loginQueueConcurrentPlayers", model.LoginQueueConcurrentPlayers.ToString());
        content = ReplaceCfgAssignment(content, "loginQueueMaxPlayers", model.LoginQueueMaxPlayers.ToString());
        content = ReplaceCfgAssignment(content, "instanceId", model.InstanceId.ToString());
        content = ReplaceCfgAssignment(content, "storageAutoFix", ToCfgBool(model.StorageAutoFix));
        return ReplaceMissionTemplate(content, model.MissionTemplate);
    }

    private static string ApplyReforger(string content, ReforgerConfigurationModel model)
    {
        var root = JsonNode.Parse(content)?.AsObject() ?? new JsonObject();
        root["bindAddress"] = model.BindAddress;
        root["bindPort"] = model.BindPort;
        root["publicAddress"] = model.PublicAddress;
        root["publicPort"] = model.PublicPort;

        var a2s = root["a2s"] as JsonObject ?? new JsonObject();
        if (a2s.Parent is null)
        {
            root["a2s"] = a2s;
        }

        a2s["address"] = model.QueryAddress;
        a2s["port"] = model.QueryPort;

        var rcon = root["rcon"] as JsonObject ?? new JsonObject();
        if (rcon.Parent is null)
        {
            root["rcon"] = rcon;
        }

        rcon["address"] = model.RconAddress;
        rcon["port"] = model.RconPort;
        rcon["password"] = model.AdminPassword ?? "";
        rcon["maxClients"] = model.RconMaxClients;

        var game = root["game"] as JsonObject ?? new JsonObject();
        if (game.Parent is null)
        {
            root["game"] = game;
        }

        game["name"] = model.ServerName;
        game["password"] = model.Password ?? "";
        game["passwordAdmin"] = model.AdminPassword ?? "";
        game["maxPlayers"] = model.MaxPlayers;
        game["scenarioId"] = model.ScenarioId;
        game["visible"] = model.Visible;
        game["supportedGameClientTypes"] = new JsonArray(model.SupportedPlatformsCsv
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => JsonValue.Create(x))
            .ToArray<JsonNode?>());
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ApplyReforgerCommon(string content, ConfigurationCommonModel model)
    {
        var root = JsonNode.Parse(content)?.AsObject() ?? new JsonObject();
        root["bindPort"] = model.Port;
        root["publicPort"] = model.Port;
        var a2s = root["a2s"] as JsonObject ?? new JsonObject();
        if (a2s.Parent is null)
        {
            root["a2s"] = a2s;
        }

        a2s["port"] = model.QueryPort;

        var rcon = root["rcon"] as JsonObject ?? new JsonObject();
        if (rcon.Parent is null)
        {
            root["rcon"] = rcon;
        }

        rcon["port"] = model.RconPort;
        rcon["password"] = model.AdminPassword ?? "";

        var game = root["game"] as JsonObject ?? new JsonObject();
        if (game.Parent is null)
        {
            root["game"] = game;
        }

        game["name"] = model.ServerName;
        game["password"] = model.Password ?? "";
        game["passwordAdmin"] = model.AdminPassword ?? "";
        game["maxPlayers"] = model.MaxPlayers;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string ReplaceCfgAssignment(string content, string key, string value)
    {
        var pattern = $@"^\s*{Regex.Escape(key)}\s*=.*?;";
        var replacement = $"{key} = {value};";
        return Regex.IsMatch(content, pattern, RegexOptions.Multiline | RegexOptions.IgnoreCase)
            ? Regex.Replace(content, pattern, replacement, RegexOptions.Multiline | RegexOptions.IgnoreCase)
            : replacement + Environment.NewLine + content;
    }

    private static string ReplaceCfgArray(string content, string key, IReadOnlyList<string> values)
    {
        var escaped = values.Select(x => $"\"{x.Replace("\"", "\\\"", StringComparison.Ordinal)}\"");
        var replacement = $"{key}[] = {{{Environment.NewLine}    {string.Join($",{Environment.NewLine}    ", escaped)}{Environment.NewLine}}};";
        var pattern = $@"^\s*{Regex.Escape(key)}\[\]\s*=\s*\{{.*?\}}\s*;";
        return Regex.IsMatch(content, pattern, RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase)
            ? Regex.Replace(content, pattern, replacement, RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase)
            : replacement + Environment.NewLine + content;
    }

    private static string ReplaceCsvArray(string content, string key, string csv)
    {
        var values = csv
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (values.Length == 0)
        {
            return content;
        }

        return ReplaceCfgArray(content, key, values);
    }

    private static string ReplaceOptionalCfgInt(string content, string key, int value) =>
        value <= 0 ? content : ReplaceCfgAssignment(content, key, value.ToString());

    private static string ReplaceMissionTemplate(string content, string missionTemplate)
    {
        if (string.IsNullOrWhiteSpace(missionTemplate))
        {
            return content;
        }

        var pattern = @"template\s*=\s*""?[^"";]+""?\s*;";
        var replacement = $"template = \"{missionTemplate.Replace("\"", "\\\"", StringComparison.Ordinal)}\";";
        return Regex.IsMatch(content, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline)
            ? Regex.Replace(content, pattern, replacement, RegexOptions.IgnoreCase | RegexOptions.Multiline)
            : content;
    }

    private static string ReplaceArma3Missions(string content, Arma3ConfigurationModel model)
    {
        var managedMissions = GetManagedMissions(model);
        if (managedMissions.Count == 0)
        {
            return content;
        }

        var missionBlocks = managedMissions
            .GroupBy(x => SanitizeCfgClassName(x.ClassName), StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToDictionary(x => SanitizeCfgClassName(x.ClassName), BuildArma3MissionBlock, StringComparer.OrdinalIgnoreCase);

        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            return content.TrimEnd()
                + Environment.NewLine
                + Environment.NewLine
                + "class Missions"
                + Environment.NewLine
                + "{"
                + Environment.NewLine
                + string.Join(Environment.NewLine, missionBlocks.Values)
                + Environment.NewLine
                + "};"
                + Environment.NewLine;
        }

        var existingBlocks = GetChildClassBlocks(content, missionsBlock);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var replacementBody = new System.Text.StringBuilder();
        var cursor = missionsBlock.BodyStart;

        foreach (var existingBlock in existingBlocks)
        {
            replacementBody.Append(content[cursor..existingBlock.Start]);
            if (missionBlocks.TryGetValue(existingBlock.Name, out var replacement))
            {
                replacementBody.Append(replacement);
                written.Add(existingBlock.Name);
            }
            else if (!IsParseableMissionBlock(content, existingBlock))
            {
                replacementBody.Append(content[existingBlock.Start..existingBlock.End]);
            }

            cursor = existingBlock.End;
        }

        replacementBody.Append(content[cursor..missionsBlock.BodyEnd]);

        foreach (var mission in missionBlocks.Where(x => !written.Contains(x.Key)))
        {
            if (replacementBody.Length > 0 && !replacementBody.ToString().EndsWith(Environment.NewLine, StringComparison.Ordinal))
            {
                replacementBody.AppendLine();
            }

            replacementBody.AppendLine();
            replacementBody.Append(mission.Value);
        }

        return content[..missionsBlock.BodyStart] + replacementBody + content[missionsBlock.BodyEnd..];
    }

    private static IReadOnlyList<Arma3MissionConfigurationModel> GetManagedMissions(Arma3ConfigurationModel model)
    {
        if (model.Missions is { Count: > 0 })
        {
            return model.Missions
                .Where(x => !string.IsNullOrWhiteSpace(x.Template))
                .ToArray();
        }

        return string.IsNullOrWhiteSpace(model.MissionTemplate)
            ? []
            : [new Arma3MissionConfigurationModel(model.MissionClassName, model.MissionTemplate, model.Difficulty, model.MissionParameters)];
    }

    private static bool IsParseableMissionBlock(string content, CfgClassBlock missionBlock)
    {
        var missionBody = content.Substring(missionBlock.BodyStart, missionBlock.BodyEnd - missionBlock.BodyStart);
        return !string.IsNullOrWhiteSpace(ReadCfgString(missionBody, "template"));
    }

    private static string BuildArma3MissionBlock(Arma3MissionConfigurationModel mission)
    {
        var className = SanitizeCfgClassName(mission.ClassName);
        var difficulty = NormalizeArma3Difficulty(mission.Difficulty);
        var template = mission.Template.Replace("\"", "\\\"", StringComparison.Ordinal);
        var lines = new List<string>
        {
            $"    class {className}",
            "    {",
            $"        template = \"{template}\";",
            $"        difficulty = \"{difficulty}\";"
        };

        var parameters = TrimCommonIndent(mission.Parameters ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(parameters))
        {
            lines.Add("        class Params");
            lines.Add("        {");
            foreach (var line in parameters.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                lines.Add($"            {line.Trim()}");
            }

            lines.Add("        };");
        }

        lines.Add("    };");
        return string.Join(Environment.NewLine, lines);
    }

    private static string ReplaceArma3DifficultyPresets(string content, Arma3DifficultyProfileModel profile)
    {
        var block = BuildArma3DifficultyPresetsBlock(profile);
        if (TryFindClassBlock(content, "DifficultyPresets", out var existing))
        {
            return content[..existing.Start] + block + content[existing.End..];
        }

        return string.IsNullOrWhiteSpace(content)
            ? block + Environment.NewLine
            : content.TrimEnd() + Environment.NewLine + Environment.NewLine + block + Environment.NewLine;
    }

    private static string BuildArma3DifficultyPresetsBlock(Arma3DifficultyProfileModel profile)
    {
        string Bool(bool value) => value ? "1" : "0";
        string Number(double value) => Math.Clamp(value, 0, 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var aiLevelPreset = Math.Clamp(profile.AiLevelPreset, 0, 3);

        return string.Join(Environment.NewLine,
        [
            "class DifficultyPresets",
            "{",
            "    class CustomDifficulty",
            "    {",
            "        class Options",
            "        {",
            $"            reducedDamage = {Bool(profile.ReducedDamage)};",
            $"            groupIndicators = {Bool(profile.GroupIndicators)};",
            $"            friendlyTags = {Bool(profile.FriendlyTags)};",
            $"            enemyTags = {Bool(profile.EnemyTags)};",
            $"            detectedMines = {Bool(profile.DetectedMines)};",
            $"            commands = {Bool(profile.Commands)};",
            $"            waypoints = {Bool(profile.Waypoints)};",
            $"            weaponInfo = {Bool(profile.WeaponInfo)};",
            $"            stanceIndicator = {Bool(profile.StanceIndicator)};",
            $"            staminaBar = {Bool(profile.StaminaBar)};",
            $"            weaponCrosshair = {Bool(profile.WeaponCrosshair)};",
            $"            visionAid = {Bool(profile.VisionAid)};",
            $"            thirdPersonView = {Bool(profile.ThirdPersonView)};",
            $"            cameraShake = {Bool(profile.CameraShake)};",
            $"            scoreTable = {Bool(profile.ScoreTable)};",
            $"            deathMessages = {Bool(profile.DeathMessages)};",
            $"            vonID = {Bool(profile.VonID)};",
            $"            mapContent = {Bool(profile.MapContent)};",
            $"            autoReport = {Bool(profile.AutoReport)};",
            $"            multipleSaves = {Bool(profile.MultipleSaves)};",
            "        };",
            $"        aiLevelPreset = {aiLevelPreset};",
            "        class CustomAILevel",
            "        {",
            $"            skillAI = {Number(profile.SkillAI)};",
            $"            precisionAI = {Number(profile.PrecisionAI)};",
            "        };",
            "    };",
            "};"
        ]);
    }

    private async Task<string> ReadArma3ProfileAsync(GameServer server, CancellationToken cancellationToken)
    {
        var path = GetArma3ProfilePath(server);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : "";
    }

    private static string GetArma3ProfilePath(GameServer server)
    {
        var fileName = MakeSafeProfileFileName(server.ProfileName) + ".Arma3Profile";
        if (Directory.Exists(server.ProfileDirectory))
        {
            var existing = Directory.EnumerateFiles(server.ProfileDirectory, fileName, SearchOption.AllDirectories)
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }
        }

        return Path.Combine(server.ProfileDirectory, fileName);
    }

    private static string MakeSafeProfileFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string((string.IsNullOrWhiteSpace(value) ? "server" : value.Trim())
            .Select(x => invalid.Contains(x) ? '_' : x)
            .ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "server" : clean;
    }

    private static string NormalizeArma3Difficulty(string? difficulty)
    {
        var value = difficulty?.Trim();
        return value?.ToLowerInvariant() switch
        {
            "recruit" => "Recruit",
            "regular" => "Regular",
            "veteran" => "Veteran",
            "custom" => "Custom",
            _ => "Regular"
        };
    }

    private static string SanitizeCfgClassName(string? value)
    {
        var clean = Regex.Replace(value ?? "", @"[^A-Za-z0-9_]", "", RegexOptions.CultureInvariant);
        if (string.IsNullOrWhiteSpace(clean))
        {
            return "Mission1";
        }

        return char.IsLetter(clean[0]) || clean[0] == '_'
            ? clean
            : "Mission" + clean;
    }

    private static bool TryFindFirstMissionBlock(string content, out CfgClassBlock block)
    {
        block = default;
        if (!TryFindClassBlock(content, "Missions", out var missionsBlock))
        {
            return false;
        }

        var missionsBody = content.Substring(missionsBlock.BodyStart, missionsBlock.BodyEnd - missionsBlock.BodyStart);
        var match = Regex.Match(missionsBody, @"\bclass\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        var absoluteStart = missionsBlock.BodyStart + match.Index;
        return TryFindClassBlockAt(content, absoluteStart, out block);
    }

    private static bool TryFindClassBlock(string content, string className, out CfgClassBlock block)
    {
        block = default;
        var match = Regex.Match(content, $@"\bclass\s+{Regex.Escape(className)}\s*\{{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        return TryFindClassBlockAt(content, match.Index, out block);
    }

    private static bool TryFindClassBlockAt(string content, int classStart, out CfgClassBlock block)
    {
        block = default;
        var nameMatch = Regex.Match(
            content[classStart..],
            @"^\s*class\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!nameMatch.Success)
        {
            return false;
        }

        var openBrace = content.IndexOf('{', classStart);
        if (openBrace < 0)
        {
            return false;
        }

        var depth = 0;
        for (var index = openBrace; index < content.Length; index++)
        {
            if (content[index] == '{')
            {
                depth++;
            }
            else if (content[index] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    var end = index + 1;
                    while (end < content.Length && char.IsWhiteSpace(content[end]))
                    {
                        end++;
                    }

                    if (end < content.Length && content[end] == ';')
                    {
                        end++;
                    }

                    block = new CfgClassBlock(nameMatch.Groups["name"].Value, classStart, openBrace + 1, index, end);
                    return true;
                }
            }
        }

        return false;
    }

    private static IReadOnlyList<CfgClassBlock> GetChildClassBlocks(string content, CfgClassBlock parentBlock)
    {
        var blocks = new List<CfgClassBlock>();
        var searchIndex = parentBlock.BodyStart;
        while (searchIndex < parentBlock.BodyEnd)
        {
            var match = Regex.Match(
                content[searchIndex..parentBlock.BodyEnd],
                @"\bclass\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success)
            {
                break;
            }

            var absoluteStart = searchIndex + match.Index;
            if (!TryFindClassBlockAt(content, absoluteStart, out var block) || block.End > parentBlock.BodyEnd)
            {
                break;
            }

            blocks.Add(block);
            searchIndex = block.End;
        }

        return blocks;
    }

    private static string TrimCommonIndent(string value)
    {
        var lines = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var nonEmpty = lines.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (nonEmpty.Length == 0)
        {
            return "";
        }

        var minIndent = nonEmpty.Min(x => x.TakeWhile(char.IsWhiteSpace).Count());
        return string.Join(Environment.NewLine, lines.Select(x => x.Length >= minIndent ? x[minIndent..] : x));
    }

    private static string ToCfgBool(bool value) => value ? "1" : "0";

    private static string QuoteCfg(string? value) =>
        "\"" + (value ?? "").Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private readonly record struct CfgClassBlock(string Name, int Start, int BodyStart, int BodyEnd, int End);
}
