using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private sealed class Arma3DifficultyProfileEditModel
    {
        public bool ManageProfileDifficulty { get; set; }
        public int AiLevelPreset { get; set; } = 3;
        public double SkillAI { get; set; } = 0.5;
        public double PrecisionAI { get; set; } = 0.5;
        public bool ReducedDamage { get; set; }
        public bool GroupIndicators { get; set; } = true;
        public bool FriendlyTags { get; set; } = true;
        public bool EnemyTags { get; set; }
        public bool DetectedMines { get; set; } = true;
        public bool Commands { get; set; } = true;
        public bool Waypoints { get; set; } = true;
        public bool WeaponInfo { get; set; } = true;
        public bool StanceIndicator { get; set; } = true;
        public bool StaminaBar { get; set; } = true;
        public bool WeaponCrosshair { get; set; }
        public bool VisionAid { get; set; }
        public bool ThirdPersonView { get; set; } = true;
        public bool CameraShake { get; set; } = true;
        public bool ScoreTable { get; set; } = true;
        public bool DeathMessages { get; set; } = true;
        public bool VonID { get; set; } = true;
        public bool MapContent { get; set; }
        public bool AutoReport { get; set; }
        public bool MultipleSaves { get; set; } = true;

        public static Arma3DifficultyProfileEditModel From(Arma3DifficultyProfileModel? model)
        {
            if (model is null)
            {
                return new();
            }

            return new()
            {
                ManageProfileDifficulty = model.ManageProfileDifficulty,
                AiLevelPreset = model.AiLevelPreset,
                SkillAI = model.SkillAI,
                PrecisionAI = model.PrecisionAI,
                ReducedDamage = model.ReducedDamage,
                GroupIndicators = model.GroupIndicators,
                FriendlyTags = model.FriendlyTags,
                EnemyTags = model.EnemyTags,
                DetectedMines = model.DetectedMines,
                Commands = model.Commands,
                Waypoints = model.Waypoints,
                WeaponInfo = model.WeaponInfo,
                StanceIndicator = model.StanceIndicator,
                StaminaBar = model.StaminaBar,
                WeaponCrosshair = model.WeaponCrosshair,
                VisionAid = model.VisionAid,
                ThirdPersonView = model.ThirdPersonView,
                CameraShake = model.CameraShake,
                ScoreTable = model.ScoreTable,
                DeathMessages = model.DeathMessages,
                VonID = model.VonID,
                MapContent = model.MapContent,
                AutoReport = model.AutoReport,
                MultipleSaves = model.MultipleSaves
            };
        }

        public Arma3DifficultyProfileModel ToModel() =>
            new(
                ManageProfileDifficulty,
                AiLevelPreset,
                SkillAI,
                PrecisionAI,
                ReducedDamage,
                GroupIndicators,
                FriendlyTags,
                EnemyTags,
                DetectedMines,
                Commands,
                Waypoints,
                WeaponInfo,
                StanceIndicator,
                StaminaBar,
                WeaponCrosshair,
                VisionAid,
                ThirdPersonView,
                CameraShake,
                ScoreTable,
                DeathMessages,
                VonID,
                MapContent,
                AutoReport,
                MultipleSaves);
    }
}
