using System.Diagnostics;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerModService
{
    private static string GetWorkshopDownloadRoot(GameServer server) =>
        Path.Combine(server.InstallationDirectory, "workshop");

    private static string GetWorkshopItemPath(GameServer server, string workshopId) =>
        Path.Combine(GetWorkshopDownloadRoot(server), "steamapps", "workshop", "content", server.GameDefinition!.SteamWorkshopAppId!.Value.ToString(), workshopId);
}
