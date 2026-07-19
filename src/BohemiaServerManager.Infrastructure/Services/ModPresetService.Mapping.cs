using System.Net;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ModPresetService
{
    private static ServerModEntryModel ToModel(ModPresetEntry entry)
    {
        var mod = entry.WorkshopMod;
        var localPath = mod?.LocalPath ?? "";
        var localPathExists = !string.IsNullOrWhiteSpace(localPath) && Directory.Exists(localPath);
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
            GetUpdateState(mod, localPath, localPathExists),
            mod?.LastUpdatedAt,
            mod?.RemoteUpdatedAt,
            null,
            null);
    }
}
