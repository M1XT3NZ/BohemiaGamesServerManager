using System.Net;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ModPresetService
{
    private static int ApplyMetadata(
        IReadOnlyList<WorkshopMod> mods,
        IReadOnlyDictionary<string, WorkshopFileMetadata> metadata)
    {
        var changed = 0;
        foreach (var mod in mods)
        {
            if (!metadata.TryGetValue(mod.WorkshopId, out var item))
            {
                continue;
            }

            var before = (mod.Title, mod.InstalledSizeBytes, mod.RemoteUpdatedAt, mod.RemoteVersion);
            if (string.IsNullOrWhiteSpace(mod.Title)
                || string.Equals(mod.Title, mod.WorkshopId, StringComparison.Ordinal)
                || string.Equals(mod.Title, $"Workshop {mod.WorkshopId}", StringComparison.Ordinal))
            {
                mod.Title = ResolveTitle(mod.WorkshopId, null, metadata);
            }

            mod.InstalledSizeBytes = item.FileSizeBytes ?? mod.InstalledSizeBytes;
            mod.RemoteUpdatedAt = item.UpdatedAt ?? mod.RemoteUpdatedAt;
            mod.RemoteVersion = item.Version ?? mod.RemoteVersion;
            if (before != (mod.Title, mod.InstalledSizeBytes, mod.RemoteUpdatedAt, mod.RemoteVersion))
            {
                changed++;
            }
        }

        return changed;
    }

    private static WorkshopModUpdateState GetUpdateState(WorkshopMod? mod, string localPath, bool localPathExists)
    {
        if (mod is null || string.IsNullOrWhiteSpace(localPath))
        {
            return WorkshopModUpdateState.NotDownloaded;
        }

        if (!localPathExists)
        {
            return WorkshopModUpdateState.Missing;
        }

        return mod.LastUpdatedAt is not null && mod.RemoteUpdatedAt is not null && mod.RemoteUpdatedAt.Value > mod.LastUpdatedAt.Value
            ? WorkshopModUpdateState.UpdateAvailable
            : WorkshopModUpdateState.Current;
    }

    private static string CleanName(string name)
    {
        var cleanName = name.Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new InvalidOperationException("Preset name is required.");
        }

        return cleanName;
    }

    private static string FormatGameName(GameDefinition? game)
    {
        if (game is null)
        {
            return "Unknown game";
        }

        return game.Kind is GameKind.DayZ or GameKind.DayZExperimental && game.SteamWorkshopAppId is not null
            ? $"{game.Name} ({game.Branch}, Workshop app {game.SteamWorkshopAppId})"
            : game.Name;
    }

    private static string ResolveTitle(
        string workshopId,
        string? title,
        IReadOnlyDictionary<string, WorkshopFileMetadata> metadata)
    {
        if (!string.IsNullOrWhiteSpace(title) && !string.Equals(title.Trim(), workshopId, StringComparison.Ordinal))
        {
            return title.Trim();
        }

        return metadata.TryGetValue(workshopId, out var item) && !string.IsNullOrWhiteSpace(item.Title)
            ? item.Title.Trim()
            : $"Workshop {workshopId}";
    }

    private static string Html(string value) => WebUtility.HtmlEncode(value);
}
