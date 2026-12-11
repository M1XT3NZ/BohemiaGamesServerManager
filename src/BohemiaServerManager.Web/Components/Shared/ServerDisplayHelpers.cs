using BohemiaServerManager.Core.Enums;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Shared;

internal static class ServerDisplayHelpers
{
    public static Color GetStatusColor(ServerRuntimeState state) => state switch
    {
        ServerRuntimeState.Running => Color.Success,
        ServerRuntimeState.Updating => Color.Info,
        ServerRuntimeState.Crashed => Color.Error,
        ServerRuntimeState.Starting or ServerRuntimeState.Stopping => Color.Warning,
        _ => Color.Default
    };

    public static string GetStatusClass(ServerRuntimeState state) => state switch
    {
        ServerRuntimeState.Running => "bsm-status-running",
        ServerRuntimeState.Updating => "bsm-status-updating",
        ServerRuntimeState.Crashed => "bsm-status-crashed",
        ServerRuntimeState.Starting or ServerRuntimeState.Stopping or ServerRuntimeState.Unresponsive => "bsm-status-transition",
        _ => "bsm-status-stopped"
    };

    public static Color GetUpdateColor(ServerUpdateStatus state) => state switch
    {
        ServerUpdateStatus.Current => Color.Success,
        ServerUpdateStatus.Pending => Color.Warning,
        ServerUpdateStatus.Updating => Color.Info,
        ServerUpdateStatus.Failed => Color.Error,
        _ => Color.Default
    };

    public static Color GetHealthColor(bool healthy) =>
        healthy ? Color.Success : Color.Warning;
}
