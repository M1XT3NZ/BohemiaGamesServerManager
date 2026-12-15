namespace BohemiaServerManager.Infrastructure.Services;

/// <summary>
/// Handles BattlEye's config file juggling for DayZ servers.
/// </summary>
/// <remarks>
/// On startup BattlEye renames <c>BEServer_x64.cfg</c> to <c>BEServer_x64_active_XXXX.cfg</c> and renames it
/// back on a clean shutdown. When the server is killed or crashes the file stays "active", and the next
/// start finds no <c>BEServer_x64.cfg</c>: BattlEye then runs without the RCon password and port, so RCon
/// silently stops working.
/// </remarks>
public static class DayZBattleEyeConfigFiles
{
    public const string ConfigFileName = "BEServer_x64.cfg";
    private const string ActiveConfigPattern = "BEServer_x64_active_*.cfg";

    public static string GetConfigPath(string profileDirectory) =>
        Path.Combine(profileDirectory, "BattlEye", ConfigFileName);

    /// <summary>
    /// The file to read the current BattlEye settings from: the regular config, or while the server
    /// runs (or after an unclean stop) the newest active copy.
    /// </summary>
    public static string GetReadablePath(string profileDirectory)
    {
        var path = GetConfigPath(profileDirectory);
        return File.Exists(path) ? path : FindActiveConfigs(profileDirectory).FirstOrDefault()?.FullName ?? path;
    }

    /// <summary>
    /// Call before starting the server. Puts a leftover active config back in place when the regular one
    /// is missing and deletes stale active copies, so BattlEye loads the RCon settings.
    /// </summary>
    /// <returns>A description of what was repaired, or null when nothing had to change.</returns>
    public static string? RestoreBeforeStart(string profileDirectory)
    {
        var active = FindActiveConfigs(profileDirectory);
        if (active.Count == 0)
        {
            return null;
        }

        var path = GetConfigPath(profileDirectory);
        string? restoredFrom = null;
        if (!File.Exists(path))
        {
            File.Move(active[0].FullName, path);
            restoredFrom = active[0].Name;
            active.RemoveAt(0);
        }

        foreach (var stale in active)
        {
            stale.Delete();
        }

        return restoredFrom is not null
            ? $"Restored {ConfigFileName} from {restoredFrom} left behind by an unclean shutdown."
            : $"Removed {active.Count} stale BattlEye active config file(s).";
    }

    private static List<FileInfo> FindActiveConfigs(string profileDirectory)
    {
        var directory = new DirectoryInfo(Path.Combine(profileDirectory, "BattlEye"));
        return directory.Exists
            ? directory.GetFiles(ActiveConfigPattern).OrderByDescending(x => x.LastWriteTimeUtc).ToList()
            : [];
    }
}
