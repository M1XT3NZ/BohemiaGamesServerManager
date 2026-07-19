using System.Text.Json.Nodes;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Providers;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Core.Validation;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace BohemiaServerManager.Tests;

public sealed partial class ServerPipelineTests
{
    [Fact]
    public async Task ConfigurationService_validates_saves_and_restores_revisions()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var invalid = await service.SaveAsync(serverId, "{ invalid json", "test-user", CancellationToken.None);
            invalid.IsValid.Should().BeFalse();

            var original = await service.ReadAsync(serverId, CancellationToken.None);
            var valid = await service.SaveAsync(serverId, original.Replace("Reforger local", "Changed Reforger", StringComparison.Ordinal), "test-user", CancellationToken.None);
            valid.IsValid.Should().BeTrue();

            var revisions = await service.GetRevisionsAsync(serverId, CancellationToken.None);
            revisions.Should().ContainSingle();

            var restored = await service.RestoreRevisionAsync(serverId, revisions.Single().Id, "test-user", CancellationToken.None);
            restored.Should().Contain("Reforger local");
            (await service.ReadAsync(serverId, CancellationToken.None)).Should().Contain("Reforger local");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_common_form_updates_cfg_values_and_creates_revision()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveCommonAsync(serverId, new ConfigurationCommonModel(
                "Changed DayZ",
                "join",
                "admin",
                50,
                2302,
                27016,
                2304), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("hostname = \"Changed DayZ\";");
            content.Should().Contain("password = \"join\";");
            content.Should().Contain("passwordAdmin = \"admin\";");
            content.Should().Contain("maxPlayers = 50;");
            content.Should().Contain("steamQueryPort = 27016;");
            (await service.GetRevisionsAsync(serverId, CancellationToken.None)).Should().ContainSingle();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_common_form_updates_reforger_json_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveCommonAsync(serverId, new ConfigurationCommonModel(
                "Changed Reforger",
                "join",
                "admin",
                64,
                2001,
                2002,
                2003), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("\"bindPort\": 2001");
            content.Should().Contain("\"port\": 2002");
            content.Should().Contain("\"name\": \"Changed Reforger\"");
            content.Should().Contain("\"maxPlayers\": 64");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_game_form_updates_arma3_cfg_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.Arma3,
                new Arma3ConfigurationModel(
                    ServerName: "Changed Arma",
                    Password: "join",
                    AdminPassword: "admin",
                    ServerCommandPassword: "command",
                    MaxPlayers: 80,
                    Persistent: false,
                    BattleEye: true,
                    VerifySignatures: 2,
                    AllowedFilePatching: 1,
                    KickDuplicate: true,
                    Loopback: false,
                    Upnp: false,
                    DrawingInMap: true,
                    DisableRemoteSensors: true,
                    Netlog: true,
                    StatisticsEnabled: false,
                    VoteMissionPlayers: 2,
                    VoteThreshold: 0.5,
                    VotingTimeout: 70,
                    RoleTimeout: 80,
                    BriefingTimeout: 90,
                    DebriefingTimeout: 100,
                    LobbyIdleTimeout: 110,
                    VonEnabled: false,
                    VonCodecQuality: 15,
                    MotdText: "Read the rules",
                    MotdInterval: 10,
                    Difficulty: "custom",
                    MissionTemplate: "Altis",
                    MissionWhitelistCsv: "Altis, Stratis",
                    AdminsCsv: "76561198000000000",
                    HeadlessClientsCsv: "127.0.0.1",
                    LocalClientsCsv: "127.0.0.1",
                    MaxPing: 250,
                    MaxDesync: 150,
                    MaxPacketLoss: 20,
                    DisconnectTimeout: 30,
                    AllowedLoadFileExtensionsCsv: "sqf, txt",
                    AllowedPreprocessFileExtensionsCsv: "sqf, hpp",
                    AllowedHtmlLoadExtensionsCsv: "html, htm",
                    AllowedHtmlLoadUrisCsv: "https://example.test",
                    FilePatchingExceptionsCsv: "76561198000000000",
                    MissionClassName: "Mission1",
                    MissionParameters: """
                        autoLoadLastGame = 60;
                        LogLevel = 2;
                        A3A_logDebugConsole = 1;
                        """,
                    DifficultyProfile: new Arma3DifficultyProfileModel(
                        ManageProfileDifficulty: true,
                        AiLevelPreset: 3,
                        SkillAI: 0.75,
                        PrecisionAI: 0.35,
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
                        MultipleSaves: true)),
                null,
                null), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("hostname = \"Changed Arma\";");
            content.Should().Contain("persistent = 0;");
            content.Should().Contain("allowedFilePatching = 1;");
            content.Should().Contain("serverCommandPassword = \"command\";");
            content.Should().Contain("kickDuplicate = 1;");
            content.Should().Contain("disableRemoteSensors = 1;");
            content.Should().Contain("statisticsEnabled = 0;");
            content.Should().Contain("maxPing = 250;");
            content.Should().Contain("allowedLoadFileExtensions[]");
            content.Should().Contain("disableVoN = 1;");
            content.Should().Contain("class Missions");
            content.Should().Contain("class Mission1");
            content.Should().Contain("template = \"Altis\";");
            content.Should().Contain("difficulty = \"Custom\";");
            content.Should().Contain("class Params");
            content.Should().Contain("autoLoadLastGame = 60;");
            content.Should().Contain("LogLevel = 2;");
            content.Should().Contain("Read the rules");
            var form = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            form.Arma3!.ServerName.Should().Be("Changed Arma");
            form.Arma3.VonEnabled.Should().BeFalse();
            form.Arma3.AdminsCsv.Should().Contain("76561198000000000");
            form.Arma3.MissionWhitelistCsv.Should().Contain("Stratis");
            form.Arma3.MissionClassName.Should().Be("Mission1");
            form.Arma3.MissionParameters.Should().Contain("A3A_logDebugConsole = 1;");
            form.Arma3.DifficultyProfile.Should().NotBeNull();
            form.Arma3.DifficultyProfile!.ManageProfileDifficulty.Should().BeTrue();
            form.Arma3.DifficultyProfile.SkillAI.Should().Be(0.75);
            var profilePath = Path.Combine(root, "profile", "default.Arma3Profile");
            File.Exists(profilePath).Should().BeTrue();
            var profileContent = await File.ReadAllTextAsync(profilePath);
            profileContent.Should().Contain("class DifficultyPresets");
            profileContent.Should().Contain("aiLevelPreset = 3;");
            profileContent.Should().Contain("skillAI = 0.75;");
            profileContent.Should().Contain("precisionAI = 0.35;");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_arma3_mission_form_updates_multiple_missions_and_preserves_unmanaged_classes()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);
            await service.SaveAsync(serverId, """
                hostname = "Arma";
                password = "";
                passwordAdmin = "";
                serverCommandPassword = "";
                maxPlayers = 32;
                class Missions
                {
                    class Mission1
                    {
                        template = "First.Altis";
                        difficulty = "Regular";
                    };
                    class CustomUnmanaged
                    {
                        note = "preserve me";
                    };
                    class Mission2
                    {
                        template = "Second.Altis";
                        difficulty = "Veteran";
                    };
                };
                """, "test-user", CancellationToken.None);

            var readForm = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            readForm.Arma3!.Missions.Should().HaveCount(2);
            readForm.Arma3.Missions.Select(x => x.ClassName).Should().Equal("Mission1", "Mission2");

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.Arma3,
                new Arma3ConfigurationModel(
                    ServerName: "Arma",
                    Password: "",
                    AdminPassword: "",
                    ServerCommandPassword: "",
                    MaxPlayers: 32,
                    Persistent: true,
                    BattleEye: true,
                    VerifySignatures: 2,
                    AllowedFilePatching: 0,
                    KickDuplicate: true,
                    Loopback: false,
                    Upnp: false,
                    DrawingInMap: true,
                    DisableRemoteSensors: false,
                    Netlog: false,
                    StatisticsEnabled: true,
                    VoteMissionPlayers: 1,
                    VoteThreshold: 0.33,
                    VotingTimeout: 60,
                    RoleTimeout: 90,
                    BriefingTimeout: 60,
                    DebriefingTimeout: 45,
                    LobbyIdleTimeout: 300,
                    VonEnabled: true,
                    VonCodecQuality: 20,
                    MotdText: "Welcome",
                    MotdInterval: 5,
                    Difficulty: "Veteran",
                    MissionTemplate: "SecondUpdated.Altis",
                    MissionWhitelistCsv: "",
                    AdminsCsv: "",
                    HeadlessClientsCsv: "",
                    LocalClientsCsv: "",
                    MaxPing: 0,
                    MaxDesync: 0,
                    MaxPacketLoss: 0,
                    DisconnectTimeout: 5,
                    AllowedLoadFileExtensionsCsv: "",
                    AllowedPreprocessFileExtensionsCsv: "",
                    AllowedHtmlLoadExtensionsCsv: "",
                    AllowedHtmlLoadUrisCsv: "",
                    FilePatchingExceptionsCsv: "",
                    MissionClassName: "Mission2",
                    MissionParameters: "updated = 1;",
                    Missions:
                    [
                        new Arma3MissionConfigurationModel("Mission2", "SecondUpdated.Altis", "Veteran", "updated = 1;"),
                        new Arma3MissionConfigurationModel("Mission3", "Third.Stratis", "Recruit", "third = 3;")
                    ]),
                null,
                null), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().NotContain("First.Altis");
            content.Should().Contain("class CustomUnmanaged");
            content.Should().Contain("note = \"preserve me\";");
            content.Should().Contain("class Mission2");
            content.Should().Contain("template = \"SecondUpdated.Altis\";");
            content.Should().Contain("class Mission3");
            content.IndexOf("class Mission2", StringComparison.Ordinal).Should().BeLessThan(content.IndexOf("class Mission3", StringComparison.Ordinal));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_game_form_updates_dayz_cfg_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.DayZ,
                null,
                new DayZConfigurationModel(
                    "Changed DayZ",
                    "join",
                    "admin",
                    55,
                    ProfileDirectory: Path.Combine(root, "profile"),
                    MissionDirectory: Path.Combine(root, "server", "mpmissions", "dayzOffline.enoch"),
                    EconomyCorePath: Path.Combine(root, "server", "mpmissions", "dayzOffline.enoch", "cfgeconomycore.xml"),
                    QueryPort: 27018,
                    BattleEyeEnabled: true,
                    BattleEyeConfigPath: Path.Combine(root, "profile", "BattlEye", "BEServer_x64.cfg"),
                    RconPassword: "rcon-secret",
                    RconPort: 27019,
                    RestrictRcon: true,
                    MaxPing: 250,
                    VerifySignatures: 2,
                    ForceSameBuild: true,
                    VonEnabled: false,
                    VonCodecQuality: 12,
                    ThirdPersonEnabled: false,
                    CrosshairEnabled: false,
                    ServerTime: "2026/07/13/12/00",
                    ServerTimeAcceleration: 4,
                    ServerNightTimeAcceleration: 8,
                    ServerTimePersistent: true,
                    LoginQueueConcurrentPlayers: 7,
                    LoginQueueMaxPlayers: 900,
                    InstanceId: 42,
                    StorageAutoFix: false,
                    MissionTemplate: "dayzOffline.enoch"),
                null), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("hostname = \"Changed DayZ\";");
            content.Should().Contain("steamQueryPort = 27018;");
            content.Should().Contain("BattlEye = 1;");
            content.Should().Contain("disableVoN = 1;");
            content.Should().Contain("disable3rdPerson = 1;");
            content.Should().Contain("template = \"dayzOffline.enoch\";");
            var battleEyeContent = await File.ReadAllTextAsync(Path.Combine(root, "profile", "BattlEye", "BEServer_x64.cfg"));
            battleEyeContent.Should().Contain("RConPassword rcon-secret");
            battleEyeContent.Should().Contain("RConPort 27019");
            battleEyeContent.Should().Contain("RestrictRCon 1");
            battleEyeContent.Should().Contain("MaxPing 250");
            var form = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            form.DayZ!.MissionTemplate.Should().Be("dayzOffline.enoch");
            form.DayZ.ThirdPersonEnabled.Should().BeFalse();
            form.DayZ.BattleEyeConfigPath.Should().EndWith(Path.Combine("BattlEye", "BEServer_x64.cfg"));
            form.DayZ.RconPassword.Should().Be("rcon-secret");
            form.DayZ.RconPort.Should().Be(27019);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_game_form_updates_reforger_json_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.ArmaReforger,
                null,
                null,
                new ReforgerConfigurationModel(
                    "Changed Reforger",
                    "join",
                    "admin",
                    48,
                    "0.0.0.0",
                    2101,
                    "example.test",
                    2101,
                    "0.0.0.0",
                    2102,
                    "127.0.0.1",
                    2103,
                    2,
                    "{abc}Missions/test.conf",
                    Visible: false,
                    "PLATFORM_PC, PLATFORM_XBL")), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("\"bindPort\": 2101");
            content.Should().Contain("\"publicAddress\": \"example.test\"");
            content.Should().Contain("\"scenarioId\": \"{abc}Missions/test.conf\"");
            content.Should().Contain("\"visible\": false");
            var form = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            form.Reforger!.ScenarioId.Should().Be("{abc}Missions/test.conf");
            form.Reforger.RconMaxClients.Should().Be(2);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ReadinessService_reports_missing_executable_before_start()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var readiness = new ServerReadinessService(db, new ServerConfigurationService(db));

            var items = await readiness.GetAsync(serverId, CancellationToken.None);

            items.Should().Contain(x => x.Name == "Server executable" && !x.IsReady);
            items.Should().Contain(x => x.Name == "Configuration validation" && x.IsReady);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerLogService_lists_and_reads_logs_only_inside_server_roots()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var logPath = Path.Combine(server.ProfileDirectory, "server.rpt");
            var blockedPath = Path.Combine(root, "outside.log");
            await File.WriteAllTextAsync(logPath, "line one\nline two");
            await File.WriteAllTextAsync(blockedPath, "outside");
            var service = new ServerLogService(db);

            var logs = await service.GetLogFilesAsync(serverId, CancellationToken.None);
            var content = await service.ReadLogFileAsync(serverId, logPath, 1024, CancellationToken.None);
            var readOutside = () => service.ReadLogFileAsync(serverId, blockedPath, 1024, CancellationToken.None);

            logs.Should().ContainSingle(x => x.FullPath == Path.GetFullPath(logPath));
            logs.Should().NotContain(x => x.FullPath == Path.GetFullPath(blockedPath));
            content.Should().Contain("line two");
            await readOutside.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*outside the approved server folders*");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }
}
