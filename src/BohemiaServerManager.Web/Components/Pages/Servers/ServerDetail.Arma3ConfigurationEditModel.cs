using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private sealed class Arma3ConfigurationEditModel
    {
        public string ServerName { get; set; } = "";
        public string? Password { get; set; }
        public string? AdminPassword { get; set; }
        public string? ServerCommandPassword { get; set; }
        public int MaxPlayers { get; set; } = 32;
        public bool Persistent { get; set; } = true;
        public bool BattleEye { get; set; } = true;
        public int VerifySignatures { get; set; } = 2;
        public int AllowedFilePatching { get; set; }
        public bool KickDuplicate { get; set; } = true;
        public bool Loopback { get; set; }
        public bool Upnp { get; set; }
        public bool DrawingInMap { get; set; } = true;
        public bool DisableRemoteSensors { get; set; }
        public bool Netlog { get; set; }
        public bool StatisticsEnabled { get; set; } = true;
        public int VoteMissionPlayers { get; set; } = 1;
        public double VoteThreshold { get; set; } = 0.33;
        public int VotingTimeout { get; set; } = 60;
        public int RoleTimeout { get; set; } = 90;
        public int BriefingTimeout { get; set; } = 60;
        public int DebriefingTimeout { get; set; } = 45;
        public int LobbyIdleTimeout { get; set; } = 300;
        public bool VonEnabled { get; set; } = true;
        public int VonCodecQuality { get; set; } = 20;
        public string MotdText { get; set; } = "";
        public int MotdInterval { get; set; } = 5;
        public string Difficulty { get; set; } = "Regular";
        public string MissionClassName { get; set; } = "Mission1";
        public string MissionTemplate { get; set; } = "";
        public List<Arma3MissionEditModel> Missions { get; set; } = [];
        public string MissionWhitelistCsv { get; set; } = "";
        public string AdminsCsv { get; set; } = "";
        public string HeadlessClientsCsv { get; set; } = "";
        public string LocalClientsCsv { get; set; } = "";
        public int MaxPing { get; set; }
        public int MaxDesync { get; set; }
        public int MaxPacketLoss { get; set; }
        public int DisconnectTimeout { get; set; } = 5;
        public string AllowedLoadFileExtensionsCsv { get; set; } = "";
        public string AllowedPreprocessFileExtensionsCsv { get; set; } = "";
        public string AllowedHtmlLoadExtensionsCsv { get; set; } = "";
        public string AllowedHtmlLoadUrisCsv { get; set; } = "";
        public string FilePatchingExceptionsCsv { get; set; } = "";
        public Arma3DifficultyProfileEditModel DifficultyProfile { get; set; } = new();

        public static Arma3ConfigurationEditModel From(Arma3ConfigurationModel model) => new()
        {
            ServerName = model.ServerName,
            Password = model.Password,
            AdminPassword = model.AdminPassword,
            ServerCommandPassword = model.ServerCommandPassword,
            MaxPlayers = model.MaxPlayers,
            Persistent = model.Persistent,
            BattleEye = model.BattleEye,
            VerifySignatures = model.VerifySignatures,
            AllowedFilePatching = model.AllowedFilePatching,
            KickDuplicate = model.KickDuplicate,
            Loopback = model.Loopback,
            Upnp = model.Upnp,
            DrawingInMap = model.DrawingInMap,
            DisableRemoteSensors = model.DisableRemoteSensors,
            Netlog = model.Netlog,
            StatisticsEnabled = model.StatisticsEnabled,
            VoteMissionPlayers = model.VoteMissionPlayers,
            VoteThreshold = model.VoteThreshold,
            VotingTimeout = model.VotingTimeout,
            RoleTimeout = model.RoleTimeout,
            BriefingTimeout = model.BriefingTimeout,
            DebriefingTimeout = model.DebriefingTimeout,
            LobbyIdleTimeout = model.LobbyIdleTimeout,
            VonEnabled = model.VonEnabled,
            VonCodecQuality = model.VonCodecQuality,
            MotdText = model.MotdText,
            MotdInterval = model.MotdInterval,
            Difficulty = string.IsNullOrWhiteSpace(model.Difficulty) ? "Regular" : model.Difficulty,
            MissionClassName = model.MissionClassName,
            MissionTemplate = model.MissionTemplate,
            Missions = Arma3MissionEditModel.FromModel(model),
            MissionWhitelistCsv = model.MissionWhitelistCsv,
            AdminsCsv = model.AdminsCsv,
            HeadlessClientsCsv = model.HeadlessClientsCsv,
            LocalClientsCsv = model.LocalClientsCsv,
            MaxPing = model.MaxPing,
            MaxDesync = model.MaxDesync,
            MaxPacketLoss = model.MaxPacketLoss,
            DisconnectTimeout = model.DisconnectTimeout,
            AllowedLoadFileExtensionsCsv = model.AllowedLoadFileExtensionsCsv,
            AllowedPreprocessFileExtensionsCsv = model.AllowedPreprocessFileExtensionsCsv,
            AllowedHtmlLoadExtensionsCsv = model.AllowedHtmlLoadExtensionsCsv,
            AllowedHtmlLoadUrisCsv = model.AllowedHtmlLoadUrisCsv,
            FilePatchingExceptionsCsv = model.FilePatchingExceptionsCsv,
            DifficultyProfile = Arma3DifficultyProfileEditModel.From(model.DifficultyProfile)
        };

        public Arma3ConfigurationModel ToModel()
        {
            var firstMission = FirstMission();
            return new Arma3ConfigurationModel(
                ServerName,
                Password,
                AdminPassword,
                ServerCommandPassword,
                MaxPlayers,
                Persistent,
                BattleEye,
                VerifySignatures,
                AllowedFilePatching,
                KickDuplicate,
                Loopback,
                Upnp,
                DrawingInMap,
                DisableRemoteSensors,
                Netlog,
                StatisticsEnabled,
                VoteMissionPlayers,
                VoteThreshold,
                VotingTimeout,
                RoleTimeout,
                BriefingTimeout,
                DebriefingTimeout,
                LobbyIdleTimeout,
                VonEnabled,
                VonCodecQuality,
                MotdText,
                MotdInterval,
                Difficulty,
                MissionTemplate,
                MissionWhitelistCsv,
                AdminsCsv,
                HeadlessClientsCsv,
                LocalClientsCsv,
                MaxPing,
                MaxDesync,
                MaxPacketLoss,
                DisconnectTimeout,
                AllowedLoadFileExtensionsCsv,
                AllowedPreprocessFileExtensionsCsv,
                AllowedHtmlLoadExtensionsCsv,
                AllowedHtmlLoadUrisCsv,
                FilePatchingExceptionsCsv,
                MissionClassName,
                firstMission?.SerializeParameters() ?? "",
                Missions
                    .Where(x => !string.IsNullOrWhiteSpace(x.Template))
                    .Select(x => x.ToModel())
                    .ToArray(),
                DifficultyProfile.ToModel());
        }

        private Arma3MissionEditModel? FirstMission()
        {
            var mission = Missions.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Template));
            if (mission is not null)
            {
                MissionClassName = mission.ClassName;
                MissionTemplate = mission.Template;
                Difficulty = mission.Difficulty;
            }

            return mission;
        }
    }
}
