using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Infrastructure.Services;

public static class DefaultConfigurationTemplateBuilder
{
    public static string Build(GameServer server, string? password, string? adminPassword) =>
        server.GameDefinition?.Kind switch
        {
            GameKind.ArmaReforger => BuildArmaReforger(server, password, adminPassword),
            GameKind.DayZ => BuildDayZ(server, password, adminPassword, "dayzOffline.chernarusplus"),
            GameKind.DayZExperimental => BuildDayZ(server, password, adminPassword, "dayzOffline.chernarusplus"),
            _ => BuildArma3(server, password, adminPassword)
        };

    private static string BuildArma3(GameServer server, string? password, string? adminPassword) => $$"""
        hostname = "{{EscapeCfg(server.Name)}}";
        password = "{{EscapeCfg(password)}}";
        passwordAdmin = "{{EscapeCfg(adminPassword)}}";
        serverCommandPassword = "";
        logFile = "server_console.log";

        maxPlayers = {{server.MaxPlayers}};
        persistent = 1;
        BattlEye = 1;
        verifySignatures = 2;
        allowedFilePatching = 0;
        kickDuplicate = 1;
        loopback = 0;
        upnp = 0;
        drawingInMap = 1;
        disableRemoteSensors = 0;
        netlog = 0;
        statisticsEnabled = 1;

        voteMissionPlayers = 1;
        voteThreshold = 0.33;
        votingTimeOut = 60;
        roleTimeOut = 90;
        briefingTimeOut = 60;
        debriefingTimeOut = 45;
        lobbyIdleTimeout = 300;

        disableVoN = 0;
        vonCodecQuality = 20;

        motd[] = {
            "Welcome to {{EscapeCfg(server.Name)}}"
        };
        motdInterval = 5;

        admins[] = {};
        headlessClients[] = {};
        localClient[] = {};
        missionWhitelist[] = {};
        allowedLoadFileExtensions[] = {"hpp", "sqs", "sqf", "fsm", "cpp", "paa", "txt", "xml", "inc", "ext", "sqm", "ods", "fxy", "lip", "csv", "kb", "bik", "bikb", "html", "htm", "biedi"};
        allowedPreprocessFileExtensions[] = {"hpp", "sqs", "sqf", "fsm", "cpp", "paa", "txt", "xml", "inc", "ext", "sqm", "ods", "fxy", "lip", "csv", "kb", "bik", "bikb", "html", "htm", "biedi"};
        allowedHTMLLoadExtensions[] = {"htm", "html", "xml", "txt"};
        allowedHTMLLoadURIs[] = {};
        filePatchingExceptions[] = {};

        class Missions
        {
        };
        """;

    private static string BuildDayZ(GameServer server, string? password, string? adminPassword, string missionTemplate) => $$"""
        hostname = "{{EscapeCfg(server.Name)}}";
        password = "{{EscapeCfg(password)}}";
        passwordAdmin = "{{EscapeCfg(adminPassword)}}";

        maxPlayers = {{server.MaxPlayers}};
        BattlEye = 1;
        verifySignatures = 2;
        forceSameBuild = 1;
        steamQueryPort = {{server.QueryPort}};

        disableVoN = 0;
        vonCodecQuality = 20;
        disable3rdPerson = 0;
        disableCrosshair = 0;

        serverTime = "SystemTime";
        serverTimeAcceleration = 1;
        serverNightTimeAcceleration = 1;
        serverTimePersistent = 0;

        guaranteedUpdates = 1;
        loginQueueConcurrentPlayers = 5;
        loginQueueMaxPlayers = 500;
        instanceId = 1;
        storageAutoFix = 1;

        class Missions
        {
            class DayZ
            {
                template = "{{EscapeCfg(missionTemplate)}}";
            };
        };
        """;

    private static string BuildArmaReforger(GameServer server, string? password, string? adminPassword) => $$"""
        {
          "bindAddress": "0.0.0.0",
          "bindPort": {{server.Port}},
          "publicAddress": "",
          "publicPort": {{server.Port}},
          "a2s": {
            "address": "0.0.0.0",
            "port": {{server.QueryPort}}
          },
          "rcon": {
            "address": "0.0.0.0",
            "port": {{server.RconPort}},
            "password": "{{EscapeJson(adminPassword)}}",
            "maxClients": 1
          },
          "game": {
            "name": "{{EscapeJson(server.Name)}}",
            "password": "{{EscapeJson(password)}}",
            "passwordAdmin": "{{EscapeJson(adminPassword)}}",
            "scenarioId": "{59AD59368755F41A}Missions/21_GM_Eden.conf",
            "maxPlayers": {{server.MaxPlayers}},
            "visible": true,
            "supportedGameClientTypes": ["PLATFORM_PC"],
            "mods": []
          }
        }
        """;

    private static string EscapeCfg(string? value) =>
        (value ?? "").Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string EscapeJson(string? value) =>
        (value ?? "").Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
