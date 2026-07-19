using System.Text.Json;
using System.Text.Json.Nodes;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerCommandService
{
    private static void DeleteFileIfSafe(string path)
    {
        ValidateDeletePath(Path.GetDirectoryName(path) ?? path);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void ValidateDeletePath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrWhiteSpace(path)
            || string.Equals(path, root, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to delete unsafe path: {path}");
        }
    }


    private static string ResolveExecutable(GameServer server, IGameServerProvider provider)
    {
        if (!string.IsNullOrWhiteSpace(server.ExecutablePath))
        {
            return server.ExecutablePath;
        }

        var executable = provider.GetExecutableName(server.GameDefinition!, OperatingSystem.IsWindows());
        return Path.Combine(server.InstallationDirectory, executable);
    }

    private static string? ValidateStartInputs(string executablePath, string workingDirectory, string configurationPath)
    {
        if (!Directory.Exists(workingDirectory))
        {
            return $"Working directory does not exist: {workingDirectory}";
        }

        if (!File.Exists(configurationPath))
        {
            return $"Configuration file does not exist: {configurationPath}";
        }

        if (!File.Exists(executablePath))
        {
            return $"Server executable was not found. Run Update first or correct the installation path. Expected: {executablePath}";
        }

        return null;
    }

    private static async Task SyncReforgerAddonPresetAsync(
        GameServer server,
        string configurationPath,
        CancellationToken cancellationToken)
    {
        var assignedEntries = server.ModAssignments
            .Where(x => x.ModPreset is not null)
            .SelectMany(x => x.ModPreset!.Entries)
            .ToArray();
        if (server.ModAssignments.All(x => x.ModPreset is null))
        {
            return;
        }

        var addonMods = assignedEntries
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .Select(x => x.WorkshopMod)
            .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.WorkshopId))
            .Cast<WorkshopMod>()
            .DistinctBy(x => x.WorkshopId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var content = await File.ReadAllTextAsync(configurationPath, cancellationToken);
        var root = JsonNode.Parse(content)?.AsObject() ?? new JsonObject();
        var game = root["game"] as JsonObject ?? new JsonObject();
        if (game.Parent is null)
        {
            root["game"] = game;
        }

        var existingVersions = (game["mods"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(x => new
            {
                ModId = x["modId"]?.GetValue<string>(),
                Version = x["version"]?.GetValue<string>()
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.ModId) && !string.IsNullOrWhiteSpace(x.Version))
            .GroupBy(x => x.ModId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Version!, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        game["mods"] = new JsonArray(addonMods
            .Select(mod =>
            {
                var item = new JsonObject
                {
                    ["modId"] = mod.WorkshopId,
                    ["name"] = string.IsNullOrWhiteSpace(mod.Title) ? mod.WorkshopId : mod.Title
                };
                if (!string.IsNullOrWhiteSpace(mod.RemoteVersion))
                {
                    item["version"] = mod.RemoteVersion;
                }
                else if (existingVersions.TryGetValue(mod.WorkshopId, out var version))
                {
                    item["version"] = version;
                }

                return item;
            })
            .ToArray<JsonNode?>());

        await File.WriteAllTextAsync(
            configurationPath,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            cancellationToken);
    }

    private static bool IsSteamGuardRequired(string line) =>
        line.Contains("steam guard code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("two-factor code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("2fa code required", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldUseCachedSteamLogin(
        SteamCredentials credentials,
        string? steamGuardCode,
        SteamSessionStatus session,
        string steamCmdDirectory) =>
        string.IsNullOrWhiteSpace(steamGuardCode)
        && !string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase)
        && session.ValidatedAt is not null
        && string.Equals(session.LoginName, credentials.LoginName, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(session.SteamCmdDirectory)
        && string.Equals(Path.GetFullPath(session.SteamCmdDirectory), Path.GetFullPath(steamCmdDirectory), StringComparison.OrdinalIgnoreCase);
}
