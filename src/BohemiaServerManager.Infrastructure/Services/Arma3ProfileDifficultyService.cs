using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using static BohemiaServerManager.Infrastructure.Services.CfgText;

namespace BohemiaServerManager.Infrastructure.Services;

internal static class Arma3ProfileDifficultyService
{
    public static async Task<Arma3DifficultyProfileModel> ReadAsync(
        GameServer server,
        CancellationToken cancellationToken)
    {
        var path = GetProfilePath(server);
        var content = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : "";
        return Read(content);
    }

    public static async Task<string?> SaveAsync(
        GameServer server,
        Arma3DifficultyProfileModel? difficultyProfile,
        CancellationToken cancellationToken)
    {
        if (difficultyProfile?.ManageProfileDifficulty != true)
        {
            return null;
        }

        var path = GetProfilePath(server);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? server.ProfileDirectory);
        var content = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : "";
        var updated = ReplaceDifficultyPresets(content, difficultyProfile);
        await File.WriteAllTextAsync(path, updated, cancellationToken);
        return path;
    }

    private static Arma3DifficultyProfileModel Read(string content)
    {
        var defaults = Default(manage: false);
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

    private static Arma3DifficultyProfileModel Default(bool manage) =>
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

    private static string ReplaceDifficultyPresets(string content, Arma3DifficultyProfileModel profile)
    {
        var block = BuildDifficultyPresetsBlock(profile);
        if (TryFindClassBlock(content, "DifficultyPresets", out var existing))
        {
            return content[..existing.Start] + block + content[existing.End..];
        }

        return string.IsNullOrWhiteSpace(content)
            ? block + Environment.NewLine
            : content.TrimEnd() + Environment.NewLine + Environment.NewLine + block + Environment.NewLine;
    }

    private static string BuildDifficultyPresetsBlock(Arma3DifficultyProfileModel profile)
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

    private static string GetProfilePath(GameServer server)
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

}
