using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private sealed class SettingsEditModel
    {
        public string Name { get; set; } = "";
        public string ProfileName { get; set; } = "";
        public string InstallationDirectory { get; set; } = "";
        public string SteamCmdDirectory { get; set; } = "";
        public string ProfileDirectory { get; set; } = "";
        public string ConfigurationDirectory { get; set; } = "";
        public int Port { get; set; }
        public int QueryPort { get; set; }
        public int RconPort { get; set; }
        public int MaxPlayers { get; set; }
        public string? CpuAffinity { get; set; }
        public string? ProcessPriority { get; set; }
        public bool AutoRestart { get; set; }
        public bool AutoUpdate { get; set; }
        public ModKeySyncMode ModKeySyncMode { get; set; } = ModKeySyncMode.Copy;
        public string? CustomKeysDirectory { get; set; }
        public string StartupParameters { get; set; } = "";
        public bool CreateMissingDirectories { get; set; } = true;
    }

    private sealed record SelectOption<T>(T Value, string Label);

    private sealed record AntistasiMapTemplateOption
    {
        public AntistasiMapTemplateOption(string value, string label, params string[] matchTokens)
            : this(value, label, false, matchTokens)
        {
        }

        public AntistasiMapTemplateOption(string value, string label, bool alwaysAvailable, params string[] matchTokens)
        {
            Value = value;
            Label = label;
            AlwaysAvailable = alwaysAvailable;
            MatchTokens = matchTokens;
        }

        public string Value { get; }
        public string Label { get; }
        public bool AlwaysAvailable { get; }
        public string[] MatchTokens { get; }
    }

    private sealed class DayZConfigurationEditModel
    {
        public string ServerName { get; set; } = "";
        public string? Password { get; set; }
        public string? AdminPassword { get; set; }
        public int MaxPlayers { get; set; } = 32;
        public string ProfileDirectory { get; set; } = "";
        public string MissionDirectory { get; set; } = "";
        public string EconomyCorePath { get; set; } = "";
        public int QueryPort { get; set; }
        public bool BattleEyeEnabled { get; set; } = true;
        public string BattleEyeConfigPath { get; set; } = "";
        public string? RconPassword { get; set; }
        public int RconPort { get; set; }
        public bool RestrictRcon { get; set; } = true;
        public int MaxPing { get; set; } = 200;
        public int VerifySignatures { get; set; } = 2;
        public bool ForceSameBuild { get; set; } = true;
        public bool VonEnabled { get; set; } = true;
        public int VonCodecQuality { get; set; } = 20;
        public bool ThirdPersonEnabled { get; set; } = true;
        public bool CrosshairEnabled { get; set; } = true;
        public string ServerTime { get; set; } = "SystemTime";
        public double ServerTimeAcceleration { get; set; } = 1;
        public double ServerNightTimeAcceleration { get; set; } = 1;
        public bool ServerTimePersistent { get; set; }
        public int LoginQueueConcurrentPlayers { get; set; } = 5;
        public int LoginQueueMaxPlayers { get; set; } = 500;
        public int InstanceId { get; set; } = 1;
        public bool StorageAutoFix { get; set; } = true;
        public string MissionTemplate { get; set; } = "dayzOffline.chernarusplus";

        public static DayZConfigurationEditModel From(DayZConfigurationModel model) => new()
        {
            ServerName = model.ServerName,
            Password = model.Password,
            AdminPassword = model.AdminPassword,
            MaxPlayers = model.MaxPlayers,
            ProfileDirectory = model.ProfileDirectory,
            MissionDirectory = model.MissionDirectory,
            EconomyCorePath = model.EconomyCorePath,
            QueryPort = model.QueryPort,
            BattleEyeEnabled = model.BattleEyeEnabled,
            BattleEyeConfigPath = model.BattleEyeConfigPath,
            RconPassword = model.RconPassword,
            RconPort = model.RconPort,
            RestrictRcon = model.RestrictRcon,
            MaxPing = model.MaxPing,
            VerifySignatures = model.VerifySignatures,
            ForceSameBuild = model.ForceSameBuild,
            VonEnabled = model.VonEnabled,
            VonCodecQuality = model.VonCodecQuality,
            ThirdPersonEnabled = model.ThirdPersonEnabled,
            CrosshairEnabled = model.CrosshairEnabled,
            ServerTime = model.ServerTime,
            ServerTimeAcceleration = model.ServerTimeAcceleration,
            ServerNightTimeAcceleration = model.ServerNightTimeAcceleration,
            ServerTimePersistent = model.ServerTimePersistent,
            LoginQueueConcurrentPlayers = model.LoginQueueConcurrentPlayers,
            LoginQueueMaxPlayers = model.LoginQueueMaxPlayers,
            InstanceId = model.InstanceId,
            StorageAutoFix = model.StorageAutoFix,
            MissionTemplate = model.MissionTemplate
        };

        public DayZConfigurationModel ToModel() => new(
            ServerName,
            Password,
            AdminPassword,
            MaxPlayers,
            ProfileDirectory,
            MissionDirectory,
            EconomyCorePath,
            QueryPort,
            BattleEyeEnabled,
            BattleEyeConfigPath,
            RconPassword,
            RconPort,
            RestrictRcon,
            MaxPing,
            VerifySignatures,
            ForceSameBuild,
            VonEnabled,
            VonCodecQuality,
            ThirdPersonEnabled,
            CrosshairEnabled,
            ServerTime,
            ServerTimeAcceleration,
            ServerNightTimeAcceleration,
            ServerTimePersistent,
            LoginQueueConcurrentPlayers,
            LoginQueueMaxPlayers,
            InstanceId,
            StorageAutoFix,
            MissionTemplate);
    }

    private sealed class ReforgerConfigurationEditModel
    {
        public string ServerName { get; set; } = "";
        public string? Password { get; set; }
        public string? AdminPassword { get; set; }
        public int MaxPlayers { get; set; } = 32;
        public string BindAddress { get; set; } = "0.0.0.0";
        public int BindPort { get; set; }
        public string PublicAddress { get; set; } = "";
        public int PublicPort { get; set; }
        public string QueryAddress { get; set; } = "0.0.0.0";
        public int QueryPort { get; set; }
        public string RconAddress { get; set; } = "0.0.0.0";
        public int RconPort { get; set; }
        public int RconMaxClients { get; set; } = 1;
        public string ScenarioId { get; set; } = "";
        public bool Visible { get; set; } = true;
        public string SupportedPlatformsCsv { get; set; } = "PLATFORM_PC";

        public static ReforgerConfigurationEditModel From(ReforgerConfigurationModel model) => new()
        {
            ServerName = model.ServerName,
            Password = model.Password,
            AdminPassword = model.AdminPassword,
            MaxPlayers = model.MaxPlayers,
            BindAddress = model.BindAddress,
            BindPort = model.BindPort,
            PublicAddress = model.PublicAddress,
            PublicPort = model.PublicPort,
            QueryAddress = model.QueryAddress,
            QueryPort = model.QueryPort,
            RconAddress = model.RconAddress,
            RconPort = model.RconPort,
            RconMaxClients = model.RconMaxClients,
            ScenarioId = model.ScenarioId,
            Visible = model.Visible,
            SupportedPlatformsCsv = model.SupportedPlatformsCsv
        };

        public ReforgerConfigurationModel ToModel() => new(
            ServerName,
            Password,
            AdminPassword,
            MaxPlayers,
            BindAddress,
            BindPort,
            PublicAddress,
            PublicPort,
            QueryAddress,
            QueryPort,
            RconAddress,
            RconPort,
            RconMaxClients,
            ScenarioId,
            Visible,
            SupportedPlatformsCsv);
    }
}
