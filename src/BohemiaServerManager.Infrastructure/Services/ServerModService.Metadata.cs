using System.Diagnostics;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerModService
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
            if (ShouldReplaceTitle(mod.Title, mod.WorkshopId, null))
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

    private static string ResolveTitle(
        string workshopId,
        string? requestedTitle,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata)
    {
        if (!string.IsNullOrWhiteSpace(requestedTitle) && !string.Equals(requestedTitle.Trim(), workshopId, StringComparison.Ordinal))
        {
            return requestedTitle.Trim();
        }

        if (metadata?.TryGetValue(workshopId, out var item) == true && !string.IsNullOrWhiteSpace(item.Title))
        {
            return item.Title.Trim();
        }

        return $"Workshop {workshopId}";
    }

    private static long? ResolveSize(
        string workshopId,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata) =>
        metadata?.TryGetValue(workshopId, out var item) == true ? item.FileSizeBytes : null;

    private static DateTimeOffset? ResolveRemoteUpdatedAt(
        string workshopId,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata) =>
        metadata?.TryGetValue(workshopId, out var item) == true ? item.UpdatedAt : null;

    private static string? ResolveVersion(
        string workshopId,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata) =>
        metadata?.TryGetValue(workshopId, out var item) == true ? item.Version : null;

    private static bool ShouldReplaceTitle(string currentTitle, string workshopId, string? requestedTitle)
    {
        if (!string.IsNullOrWhiteSpace(requestedTitle))
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(currentTitle)
            || string.Equals(currentTitle, workshopId, StringComparison.Ordinal)
            || string.Equals(currentTitle, $"Workshop {workshopId}", StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> ExtractWorkshopIds(string value, bool usesReforgerAddons) =>
        Regex.Matches(
                value,
                usesReforgerAddons ? @"(?<![A-Fa-f0-9])[A-Fa-f0-9]{16}(?![A-Fa-f0-9])" : @"\d{4,}",
                RegexOptions.CultureInvariant)
            .Select(x => usesReforgerAddons ? x.Value.ToUpperInvariant() : x.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string NormalizeWorkshopId(string workshopId, bool usesReforgerAddons)
    {
        workshopId = workshopId.Trim();
        if (usesReforgerAddons)
        {
            if (!Regex.IsMatch(workshopId, @"\A[A-Fa-f0-9]{16}\z", RegexOptions.CultureInvariant))
            {
                throw new InvalidOperationException("Reforger add-on ID must be a 16-character hexadecimal value.");
            }

            return workshopId.ToUpperInvariant();
        }

        if (string.IsNullOrWhiteSpace(workshopId) || !workshopId.All(char.IsDigit))
        {
            throw new InvalidOperationException("Workshop ID must contain digits only.");
        }

        return workshopId;
    }

    private static void ThrowIfReforgerAddons(GameServer server)
    {
        if (server.GameDefinition?.UsesReforgerAddons == true)
        {
            throw new InvalidOperationException("Reforger add-ons are applied through server.json game.mods and are downloaded by Arma Reforger on start; SteamCMD Workshop update actions are not supported.");
        }
    }
}
