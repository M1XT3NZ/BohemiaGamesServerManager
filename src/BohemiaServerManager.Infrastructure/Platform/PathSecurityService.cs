using BohemiaServerManager.Core.Abstractions;

namespace BohemiaServerManager.Infrastructure.Platform;

public sealed class PathSecurityService : IPathSecurityService
{
    public string GetFullPath(string path) => Path.GetFullPath(path);

    public bool IsPathInsideRoot(string rootPath, string candidatePath)
    {
        var root = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(candidatePath);
        return candidate.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
