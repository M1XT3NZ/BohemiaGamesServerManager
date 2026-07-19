using System.Diagnostics;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerModService
{
    private static int CopyKeys(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        var copied = 0;
        foreach (var key in keySources)
        {
            var target = Path.Combine(keysDirectory, Path.GetFileName(key.Path));
            ReplaceExistingFileSystemEntry(target);
            File.Copy(key.Path, target, overwrite: true);
            copied++;
        }

        return copied;
    }

    private static int SyncKeySymbolicLinks(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        var linked = 0;
        foreach (var key in keySources)
        {
            var target = Path.Combine(keysDirectory, Path.GetFileName(key.Path));
            ReplaceExistingFileSystemEntry(target);
            File.CreateSymbolicLink(target, key.Path);
            linked++;
        }

        return linked;
    }

    private static int SyncKeyDirectoryJunctions(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException("Windows directory junction key sync is only supported on Windows.");
        }

        var linkedKeyCount = 0;
        var sourceDirectories = keySources
            .GroupBy(x => x.Directory, StringComparer.OrdinalIgnoreCase)
            .Select((group, index) => new
            {
                SourceDirectory = group.Key,
                KeyCount = group.Count(),
                LinkDirectory = Path.Combine(keysDirectory, $"mod-keys-{index + 1:000}-{SanitizeFileName(Path.GetFileName(Path.GetDirectoryName(group.Key)) ?? "mod")}")
            });

        foreach (var source in sourceDirectories)
        {
            ReplaceExistingFileSystemEntry(source.LinkDirectory);
            CreateWindowsJunction(source.LinkDirectory, source.SourceDirectory);
            linkedKeyCount += source.KeyCount;
        }

        return linkedKeyCount;
    }

    private static int CountDirectFolderKeys(string keysDirectory) =>
        Directory.Exists(keysDirectory)
            ? Directory.EnumerateFiles(keysDirectory, "*.bikey", SearchOption.AllDirectories).Count()
            : 0;

    private static string GetKeysDirectory(GameServer server) =>
        string.IsNullOrWhiteSpace(server.CustomKeysDirectory)
            ? Path.Combine(server.InstallationDirectory, "keys")
            : Path.GetFullPath(server.CustomKeysDirectory);

    private static string FormatKeySyncMode(ModKeySyncMode mode) => mode switch
    {
        ModKeySyncMode.SymbolicLink => "symbolic links",
        ModKeySyncMode.WindowsDirectoryJunction => "Windows directory junctions",
        ModKeySyncMode.DirectFolderReference => "direct folder reference",
        _ => "copy"
    };

    private static void ReplaceExistingFileSystemEntry(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
            return;
        }

        if (Directory.Exists(path))
        {
            Directory.Delete(path);
        }
    }

    private static void CreateWindowsJunction(string linkDirectory, string targetDirectory)
    {
        var result = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            ArgumentList = { "/c", $"mklink /J \"{linkDirectory}\" \"{targetDirectory}\"" },
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        }) ?? throw new InvalidOperationException("Failed to start mklink.");

        result.WaitForExit();
        if (result.ExitCode != 0)
        {
            var error = result.StandardError.ReadToEnd();
            var output = result.StandardOutput.ReadToEnd();
            throw new InvalidOperationException($"Failed to create directory junction: {error}{output}");
        }
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "mod" : sanitized;
    }

    private sealed record ModKeySource(string Path, string Directory);
}
