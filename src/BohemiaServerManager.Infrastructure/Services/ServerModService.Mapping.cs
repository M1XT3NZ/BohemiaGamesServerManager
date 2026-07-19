using System.Diagnostics;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerModService
{
    private static ServerModEntryModel ToModel(ModPresetEntry entry, IReadOnlyDictionary<string, ServerEvent> updateEvents)
    {
        var mod = entry.WorkshopMod;
        var localPath = mod?.LocalPath ?? "";
        var localPathExists = !string.IsNullOrWhiteSpace(localPath) && Directory.Exists(localPath);
        var status = GetUpdateState(mod, updateEvents);
        return new ServerModEntryModel(
            entry.Id,
            entry.WorkshopModId,
            mod?.WorkshopId ?? "",
            mod?.Title ?? "",
            localPath,
            entry.SortOrder,
            entry.IsEnabled,
            entry.IsServerSide,
            entry.IsHeadlessClientSide,
            mod?.IsClientSide ?? true,
            localPathExists,
            status.State,
            mod?.LastUpdatedAt,
            mod?.RemoteUpdatedAt,
            status.Message,
            status.EventAt);
    }

    private static (WorkshopModUpdateState State, string? Message, DateTimeOffset? EventAt) GetUpdateState(
        WorkshopMod? mod,
        IReadOnlyDictionary<string, ServerEvent> updateEvents)
    {
        if (mod is null || string.IsNullOrWhiteSpace(mod.WorkshopId))
        {
            return (WorkshopModUpdateState.NotDownloaded, null, null);
        }

        updateEvents.TryGetValue(mod.WorkshopId, out var lastEvent);
        var lastEventIsNewer = lastEvent is not null
            && (mod.LastUpdatedAt is null || lastEvent.CreatedAt >= mod.LastUpdatedAt.Value);
        if (lastEventIsNewer && lastEvent!.EventType == "ModUpdateFailed")
        {
            return (WorkshopModUpdateState.Failed, lastEvent.Message, lastEvent.CreatedAt);
        }

        if (!string.IsNullOrWhiteSpace(mod.LocalPath) && !Directory.Exists(mod.LocalPath))
        {
            return (WorkshopModUpdateState.Missing, "Local mod folder is missing.", lastEvent?.CreatedAt);
        }

        if (mod.LastUpdatedAt is not null && mod.RemoteUpdatedAt is not null && mod.RemoteUpdatedAt.Value > mod.LastUpdatedAt.Value)
        {
            return (WorkshopModUpdateState.UpdateAvailable, "Workshop item has changed since the last successful download.", lastEvent?.CreatedAt);
        }

        if (mod.LastUpdatedAt is not null || (!string.IsNullOrWhiteSpace(mod.LocalPath) && Directory.Exists(mod.LocalPath)))
        {
            return (WorkshopModUpdateState.Current, lastEvent?.Message, lastEvent?.CreatedAt);
        }

        return (WorkshopModUpdateState.NotDownloaded, lastEvent?.Message, lastEvent?.CreatedAt);
    }
}
