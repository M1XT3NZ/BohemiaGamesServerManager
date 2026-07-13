using System.Text;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerLogService(ApplicationDbContext dbContext)
{
    private static readonly string[] SupportedExtensions =
    [
        ".log",
        ".rpt",
        ".txt",
        ".mdmp",
        ".adm",
        ".bidmp"
    ];

    public async Task<IReadOnlyList<ServerLogFileModel>> GetLogFilesAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var roots = GetApprovedRoots(server);
        var files = new List<ServerLogFileModel>();

        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsSupportedLogFile(file) || !IsInsideAnyRoot(roots, file))
                {
                    continue;
                }

                var info = new FileInfo(file);
                files.Add(new ServerLogFileModel(
                    info.FullName,
                    GetDisplayPath(roots, info.FullName),
                    info.Length,
                    info.LastWriteTimeUtc));
            }
        }

        return files
            .OrderByDescending(x => x.LastWriteTime)
            .ThenBy(x => x.DisplayPath, StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .ToArray();
    }

    public async Task<string> ReadLogFileAsync(Guid serverId, string path, int maxBytes, CancellationToken cancellationToken)
    {
        if (maxBytes <= 0)
        {
            throw new InvalidOperationException("Maximum read size must be greater than zero.");
        }

        var server = await LoadServerAsync(serverId, cancellationToken);
        var roots = GetApprovedRoots(server);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath) || !IsSupportedLogFile(fullPath) || !IsInsideAnyRoot(roots, fullPath))
        {
            throw new InvalidOperationException("Log file is outside the approved server folders or is not supported.");
        }

        await using var stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > maxBytes)
        {
            stream.Seek(-maxBytes, SeekOrigin.End);
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    public async Task<ServerLogCleanupResult> CleanupAsync(Guid serverId, ServerLogRetentionSettings settings, CancellationToken cancellationToken)
    {
        var files = (await GetLogFilesAsync(serverId, cancellationToken))
            .Select(x => new FileInfo(x.FullPath))
            .Where(x => x.Exists)
            .OrderBy(x => x.LastWriteTimeUtc)
            .ToList();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-settings.NormalizedRetentionDays);
        var deletedFiles = 0;
        var deletedBytes = 0L;

        foreach (var file in files.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.LastWriteTimeUtc <= cutoff)
            {
                deletedBytes += file.Length;
                file.Delete();
                files.Remove(file);
                deletedFiles++;
            }
        }

        var retainedBytes = files.Sum(x => x.Length);
        foreach (var file in files)
        {
            if (retainedBytes <= settings.NormalizedMaximumRetainedBytes)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            retainedBytes -= file.Length;
            deletedBytes += file.Length;
            file.Delete();
            deletedFiles++;
        }

        return new ServerLogCleanupResult(deletedFiles, deletedBytes);
    }

    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private static IReadOnlyList<string> GetApprovedRoots(GameServer server) =>
        new[]
        {
            server.InstallationDirectory,
            server.ProfileDirectory,
            server.ConfigurationDirectory,
            Path.Combine(server.InstallationDirectory, "logs"),
            Path.Combine(server.ProfileDirectory, "logs")
        }
        .Where(x => !string.IsNullOrWhiteSpace(x) && Path.IsPathRooted(x))
        .Select(Path.GetFullPath)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static bool IsSupportedLogFile(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static bool IsInsideAnyRoot(IReadOnlyList<string> roots, string path)
    {
        var fullPath = Path.GetFullPath(path);
        return roots.Any(root => IsInsideRoot(root, fullPath));
    }

    private static bool IsInsideRoot(string root, string path)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normalizedPath = Path.GetFullPath(path);
        return normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetDisplayPath(IReadOnlyList<string> roots, string path)
    {
        var root = roots
            .Where(x => IsInsideRoot(x, path))
            .OrderByDescending(x => x.Length)
            .FirstOrDefault();
        return root is null ? Path.GetFileName(path) : Path.GetRelativePath(root, path);
    }
}
