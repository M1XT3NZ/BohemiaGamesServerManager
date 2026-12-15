using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using static BohemiaServerManager.Infrastructure.Services.CfgText;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerConfigurationService
{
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

    private static Arma3ConfigurationModel ReadArma3(string content, GameServer server, Arma3DifficultyProfileModel? difficultyProfile)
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
            difficultyProfile);
    }

    private static DayZConfigurationModel ReadDayZ(string content, GameServer server)
    {
        var missionTemplate = ReadMissionTemplate(content) ?? "dayzOffline.chernarusplus";
        var battleEye = ReadDayZBattleEyeConfig(server);
        return new DayZConfigurationModel(
            ReadCfgString(content, "hostname") ?? server.Name,
            ReadCfgString(content, "password"),
            ReadCfgString(content, "passwordAdmin"),
            ReadCfgInt(content, "maxPlayers") ?? server.MaxPlayers,
            server.ProfileDirectory,
            GetDayZMissionDirectory(server, missionTemplate),
            GetDayZEconomyCorePath(server, missionTemplate),
            ReadCfgInt(content, "steamQueryPort") ?? server.QueryPort,
            ReadCfgBool(content, "BattlEye") ?? true,
            battleEye.Path,
            battleEye.RconPassword,
            battleEye.RconPort ?? server.RconPort,
            battleEye.RestrictRcon ?? true,
            battleEye.MaxPing ?? 200,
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
            missionTemplate);
    }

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
        content = ReplaceCfgAssignment(content, "BattlEye", ToCfgBool(model.BattleEyeEnabled));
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

    private static DayZBattleEyeConfiguration ReadDayZBattleEyeConfig(GameServer server)
    {
        // Always report (and later write) the regular config path, but read the active copy BattlEye
        // leaves behind while running or after an unclean stop, so the form shows the real settings.
        var path = GetDayZBattleEyeConfigPath(server);
        var readablePath = DayZBattleEyeConfigFiles.GetReadablePath(server.ProfileDirectory);
        if (!File.Exists(readablePath))
        {
            return new DayZBattleEyeConfiguration(path, null, null, null, null);
        }

        var content = File.ReadAllText(readablePath);
        return new DayZBattleEyeConfiguration(
            path,
            ReadBattleEyeString(content, "RConPassword"),
            ReadBattleEyeInt(content, "RConPort"),
            ReadBattleEyeBool(content, "RestrictRCon"),
            ReadBattleEyeInt(content, "MaxPing"));
    }

    private static async Task WriteDayZBattleEyeConfigAsync(
        GameServer server,
        DayZConfigurationModel model,
        CancellationToken cancellationToken)
    {
        var path = string.IsNullOrWhiteSpace(model.BattleEyeConfigPath)
            ? GetDayZBattleEyeConfigPath(server)
            : model.BattleEyeConfigPath;

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var lines = new[]
        {
            $"RConPassword {model.RconPassword ?? ""}",
            $"RConPort {model.RconPort}",
            $"RestrictRCon {(model.RestrictRcon ? 1 : 0)}",
            $"MaxPing {model.MaxPing}"
        };
        await File.WriteAllLinesAsync(path, lines, cancellationToken);
    }

    private static string GetDayZBattleEyeConfigPath(GameServer server) =>
        DayZBattleEyeConfigFiles.GetConfigPath(server.ProfileDirectory);

    private static string GetDayZMissionDirectory(GameServer server, string missionTemplate) =>
        Path.Combine(server.InstallationDirectory, "mpmissions", missionTemplate);

    private static string GetDayZEconomyCorePath(GameServer server, string missionTemplate) =>
        Path.Combine(GetDayZMissionDirectory(server, missionTemplate), "cfgeconomycore.xml");

    private static string? ReadBattleEyeString(string content, string key)
    {
        var match = Regex.Match(content, $@"^\s*{Regex.Escape(key)}\s+(?<value>.*?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["value"].Value.Trim() : null;
    }

    private static int? ReadBattleEyeInt(string content, string key) =>
        int.TryParse(ReadBattleEyeString(content, key), out var value) ? value : null;

    private static bool? ReadBattleEyeBool(string content, string key) =>
        ReadBattleEyeString(content, key)?.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" => true,
            "0" or "false" or "no" => false,
            _ => null
        };

    private sealed record DayZBattleEyeConfiguration(
        string Path,
        string? RconPassword,
        int? RconPort,
        bool? RestrictRcon,
        int? MaxPing);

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
}
