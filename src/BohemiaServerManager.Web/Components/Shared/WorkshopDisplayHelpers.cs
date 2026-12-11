using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Shared;

internal static class WorkshopDisplayHelpers
{
    public static Color GetModStatusColor(WorkshopModUpdateState state) => state switch
    {
        WorkshopModUpdateState.Current => Color.Success,
        WorkshopModUpdateState.UpdateAvailable => Color.Info,
        WorkshopModUpdateState.Failed => Color.Error,
        WorkshopModUpdateState.Missing => Color.Warning,
        WorkshopModUpdateState.NotDownloaded => Color.Warning,
        _ => Color.Default
    };

    public static string GetModStatusText(WorkshopModUpdateState state) => state switch
    {
        WorkshopModUpdateState.Current => "Downloaded",
        WorkshopModUpdateState.UpdateAvailable => "Update available",
        WorkshopModUpdateState.Failed => "Update failed",
        WorkshopModUpdateState.Missing => "Folder missing",
        _ => "Needs download"
    };

    public static string GetModStatusTooltip(ServerModEntryModel entry) =>
        string.IsNullOrWhiteSpace(entry.LastUpdateMessage)
            ? GetModStatusText(entry.UpdateState)
            : entry.LastUpdateMessage;

    public static Color GetCollectionPreviewColor(WorkshopCollectionPreviewItemModel item) =>
        item.IsAlreadyAssigned || item.IsDuplicateInCollection ? Color.Warning : Color.Success;

    public static string GetCollectionPreviewStatus(WorkshopCollectionPreviewItemModel item)
    {
        if (item.IsAlreadyAssigned)
        {
            return "Already assigned";
        }

        return item.IsDuplicateInCollection ? "Duplicate" : "New";
    }
}
