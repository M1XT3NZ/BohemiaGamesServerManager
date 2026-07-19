using System.Diagnostics;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerModService
{
    private const string ManagedKeyManifestFileName = ".bsm-managed-keys.txt";

    private static int CopyKeys(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        ClearManagedKeyFiles(keysDirectory);
        var copied = 0;
        var managedTargets = new List<string>();
        foreach (var key in keySources)
        {
            var target = GetManagedKeyTargetPath(keysDirectory, key.Path, managedTargets);
            File.Copy(key.Path, target, overwrite: true);
            managedTargets.Add(Path.GetFileName(target));
            copied++;
        }

        WriteManagedKeyManifest(keysDirectory, managedTargets);
        return copied;
    }

    private static int SyncKeySymbolicLinks(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        ClearManagedKeyFiles(keysDirectory);
        var linked = 0;
        var managedTargets = new List<string>();
        foreach (var key in keySources)
        {
            var target = GetManagedKeyTargetPath(keysDirectory, key.Path, managedTargets);
            File.CreateSymbolicLink(target, key.Path);
            managedTargets.Add(Path.GetFileName(target));
            linked++;
        }

        WriteManagedKeyManifest(keysDirectory, managedTargets);
        return linked;
    }

    private static int SyncKeyDirectoryJunctions(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException("Windows directory junction key sync is only supported on Windows.");
        }

        ClearManagedKeyJunctions(keysDirectory);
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

    private static void ClearManagedKeyFiles(string keysDirectory)
    {
        if (!Directory.Exists(keysDirectory))
        {
            return;
        }

        foreach (var keyFile in ReadManagedKeyManifest(keysDirectory))
        {
            ReplaceExistingFileSystemEntry(keyFile);
        }

        DeleteManagedKeyManifest(keysDirectory);
        ClearManagedKeyJunctions(keysDirectory);
    }

    private static string GetManagedKeyTargetPath(
        string keysDirectory,
        string sourceKeyPath,
        IReadOnlyCollection<string> pendingManagedTargets)
    {
        var sourceFileName = Path.GetFileName(sourceKeyPath);
        var baseName = Path.GetFileNameWithoutExtension(sourceFileName);
        var extension = Path.GetExtension(sourceFileName);
        var pending = pendingManagedTargets.ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < 10_000; index++)
        {
            var candidateFileName = index == 0
                ? sourceFileName
                : $"{baseName}.bsm-{index:000}{extension}";
            if (pending.Contains(candidateFileName))
            {
                continue;
            }

            var candidatePath = Path.Combine(keysDirectory, candidateFileName);
            if (!File.Exists(candidatePath) && !Directory.Exists(candidatePath))
            {
                return candidatePath;
            }
        }

        throw new InvalidOperationException($"Could not allocate a managed key file name for {sourceFileName}.");
    }

    private static IReadOnlyList<string> ReadManagedKeyManifest(string keysDirectory)
    {
        var manifestPath = GetManagedKeyManifestPath(keysDirectory);
        if (!File.Exists(manifestPath))
        {
            return [];
        }

        return File.ReadAllLines(manifestPath)
            .Select(x => x.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(Path.GetFileName)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.Combine(keysDirectory, x!))
            .ToArray();
    }

    private static void WriteManagedKeyManifest(string keysDirectory, IReadOnlyCollection<string> managedTargets)
    {
        var manifestPath = GetManagedKeyManifestPath(keysDirectory);
        if (managedTargets.Count == 0)
        {
            DeleteManagedKeyManifest(keysDirectory);
            return;
        }

        File.WriteAllLines(
            manifestPath,
            managedTargets
                .Select(Path.GetFileName)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase));
    }

    private static void DeleteManagedKeyManifest(string keysDirectory)
    {
        var manifestPath = GetManagedKeyManifestPath(keysDirectory);
        if (File.Exists(manifestPath))
        {
            File.Delete(manifestPath);
        }
    }

    private static string GetManagedKeyManifestPath(string keysDirectory) =>
        Path.Combine(keysDirectory, ManagedKeyManifestFileName);

    private static void ClearManagedKeyJunctions(string keysDirectory)
    {
        if (!Directory.Exists(keysDirectory))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(keysDirectory, "mod-keys-*", SearchOption.TopDirectoryOnly))
        {
            Directory.Delete(directory);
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
