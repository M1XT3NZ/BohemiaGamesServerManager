using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Collections.Concurrent;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamCmdService(ILogger<SteamCmdService> logger) : ISteamCmdService
{
    private static readonly Uri WindowsDownload = new("https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip");
    private static readonly Uri LinuxDownload = new("https://steamcdn-a.akamaihd.net/client/installer/steamcmd_linux.tar.gz");
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> DirectoryLocks = new(StringComparer.OrdinalIgnoreCase);

    public async IAsyncEnumerable<SteamCmdOutput> InstallOrUpdateAsync(
        SteamCmdOperationRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await EnsureInstalledAsync(request.SteamCmdDirectory, cancellationToken);

        Directory.CreateDirectory(request.InstallationDirectory);
        var directoryLock = GetDirectoryLock(request.SteamCmdDirectory);
        await directoryLock.WaitAsync(cancellationToken);
        yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD session acquired.", false);

        try
        {
            var executable = GetSteamCmdExecutable(request.SteamCmdDirectory);
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = request.SteamCmdDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("+force_install_dir");
            startInfo.ArgumentList.Add(request.InstallationDirectory);
            startInfo.ArgumentList.Add("+login");
            startInfo.ArgumentList.Add(string.IsNullOrWhiteSpace(request.LoginName) ? "anonymous" : request.LoginName);
            if (!string.IsNullOrWhiteSpace(request.Password))
            {
                startInfo.ArgumentList.Add(request.Password);
                if (!string.IsNullOrWhiteSpace(request.SteamGuardCode))
                {
                    startInfo.ArgumentList.Add(request.SteamGuardCode);
                }
            }

            startInfo.ArgumentList.Add("+app_update");
            startInfo.ArgumentList.Add(request.AppId.ToString());
            if (!string.IsNullOrWhiteSpace(request.BetaBranch))
            {
                startInfo.ArgumentList.Add("-beta");
                startInfo.ArgumentList.Add(request.BetaBranch);
            }

            if (request.ValidateFiles)
            {
                startInfo.ArgumentList.Add("validate");
            }

            foreach (var argument in request.AdditionalArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            startInfo.ArgumentList.Add("+quit");

            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            logger.LogInformation("Starting SteamCMD update for app {AppId} into {InstallationDirectory}", request.AppId, request.InstallationDirectory);

            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
            var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
            try
            {
                await foreach (var line in MergeAsync(stdout, stderr, cancellationToken))
                {
                    if (!string.IsNullOrWhiteSpace(request.SteamGuardCode) && RequestsSteamGuardCode(line.Line))
                    {
                        await process.StandardInput.WriteLineAsync(request.SteamGuardCode.AsMemory(), cancellationToken);
                    }

                    yield return line;
                }

                await process.WaitForExitAsync(cancellationToken);
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow,
                    process.ExitCode == 0 ? "SteamCMD operation completed." : $"SteamCMD exited with code {process.ExitCode}.",
                    process.ExitCode != 0);
            }
            finally
            {
                if (cancellationToken.IsCancellationRequested && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
        }
        finally
        {
            directoryLock.Release();
        }
    }

    public async IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemAsync(
        SteamCmdWorkshopRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await EnsureInstalledAsync(request.SteamCmdDirectory, cancellationToken);
        Directory.CreateDirectory(request.DownloadDirectory);
        var directoryLock = GetDirectoryLock(request.SteamCmdDirectory);
        await directoryLock.WaitAsync(cancellationToken);
        yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD session acquired.", false);

        try
        {
            var executable = GetSteamCmdExecutable(request.SteamCmdDirectory);
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = request.SteamCmdDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("+force_install_dir");
            startInfo.ArgumentList.Add(request.DownloadDirectory);
            startInfo.ArgumentList.Add("+login");
            startInfo.ArgumentList.Add(string.IsNullOrWhiteSpace(request.LoginName) ? "anonymous" : request.LoginName);
            if (!string.IsNullOrWhiteSpace(request.Password))
            {
                startInfo.ArgumentList.Add(request.Password);
                if (!string.IsNullOrWhiteSpace(request.SteamGuardCode))
                {
                    startInfo.ArgumentList.Add(request.SteamGuardCode);
                }
            }

            startInfo.ArgumentList.Add("+workshop_download_item");
            startInfo.ArgumentList.Add(request.WorkshopAppId.ToString());
            startInfo.ArgumentList.Add(request.WorkshopId);
            startInfo.ArgumentList.Add("validate");
            foreach (var argument in request.AdditionalArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            startInfo.ArgumentList.Add("+quit");

            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            logger.LogInformation("Starting SteamCMD workshop download for app {WorkshopAppId} item {WorkshopId}", request.WorkshopAppId, request.WorkshopId);

            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            try
            {
                var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
                var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
                await foreach (var line in MergeAsync(stdout, stderr, cancellationToken))
                {
                    if (!string.IsNullOrWhiteSpace(request.SteamGuardCode) && RequestsSteamGuardCode(line.Line))
                    {
                        await process.StandardInput.WriteLineAsync(request.SteamGuardCode.AsMemory(), cancellationToken);
                    }

                    yield return line;
                }

                await process.WaitForExitAsync(cancellationToken);
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow,
                    process.ExitCode == 0 ? "SteamCMD workshop operation completed." : $"SteamCMD exited with code {process.ExitCode}.",
                    process.ExitCode != 0);
            }
            finally
            {
                if (cancellationToken.IsCancellationRequested && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
        }
        finally
        {
            directoryLock.Release();
        }
    }

    public async Task EnsureInstalledAsync(string steamCmdDirectory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(steamCmdDirectory);
        var executable = GetSteamCmdExecutable(steamCmdDirectory);
        if (File.Exists(executable))
        {
            return;
        }

        using var http = new HttpClient();
        if (OperatingSystem.IsWindows())
        {
            var archive = Path.Combine(steamCmdDirectory, "steamcmd.zip");
            await using (var stream = await http.GetStreamAsync(WindowsDownload, cancellationToken))
            await using (var file = File.Create(archive))
            {
                await stream.CopyToAsync(file, cancellationToken);
            }

            ZipFile.ExtractToDirectory(archive, steamCmdDirectory, overwriteFiles: true);
            File.Delete(archive);
            return;
        }

        var tarball = Path.Combine(steamCmdDirectory, "steamcmd_linux.tar.gz");
        await using (var stream = await http.GetStreamAsync(LinuxDownload, cancellationToken))
        await using (var file = File.Create(tarball))
        {
            await stream.CopyToAsync(file, cancellationToken);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "tar",
            WorkingDirectory = steamCmdDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-xzf");
        startInfo.ArgumentList.Add(tarball);
        using var tar = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not extract SteamCMD.");
        await tar.WaitForExitAsync(cancellationToken);
        File.Delete(tarball);
    }

    public async Task<string?> TryReadInstalledBuildIdAsync(string installationDirectory, int appId, CancellationToken cancellationToken)
    {
        var manifest = Path.Combine(installationDirectory, "steamapps", $"appmanifest_{appId}.acf");
        if (!File.Exists(manifest))
        {
            return null;
        }

        var lines = await File.ReadAllLinesAsync(manifest, cancellationToken);
        var buildLine = lines.FirstOrDefault(x => x.Contains("\"buildid\"", StringComparison.OrdinalIgnoreCase));
        return buildLine?.Split('"', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
    }

    private static string GetSteamCmdExecutable(string directory) =>
        Path.Combine(directory, OperatingSystem.IsWindows() ? "steamcmd.exe" : "steamcmd.sh");

    private static SemaphoreSlim GetDirectoryLock(string directory) =>
        DirectoryLocks.GetOrAdd(Path.GetFullPath(directory), _ => new SemaphoreSlim(1, 1));

    private static async IAsyncEnumerable<SteamCmdOutput> ReadLinesAsync(
        StreamReader reader,
        bool isError,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                yield break;
            }

            yield return new SteamCmdOutput(DateTimeOffset.UtcNow, Sanitize(line), isError);
        }
    }

    private static async IAsyncEnumerable<SteamCmdOutput> MergeAsync(
        IAsyncEnumerable<SteamCmdOutput> left,
        IAsyncEnumerable<SteamCmdOutput> right,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var item in left.WithCancellation(cancellationToken))
        {
            yield return item;
        }

        await foreach (var item in right.WithCancellation(cancellationToken))
        {
            yield return item;
        }
    }

    private static string Sanitize(string line)
    {
        if (RequestsSteamGuardCode(line))
        {
            return line.Contains("2fa", StringComparison.OrdinalIgnoreCase)
                ? "2FA code required."
                : line.Contains("two-factor", StringComparison.OrdinalIgnoreCase)
                    ? "Two-factor code required."
                    : "Steam Guard code required.";
        }

        return line.Contains("password", StringComparison.OrdinalIgnoreCase)
            || line.Contains("token", StringComparison.OrdinalIgnoreCase)
                ? "[redacted]"
                : line;
    }

    private static bool RequestsSteamGuardCode(string line) =>
        line.Contains("steam guard", StringComparison.OrdinalIgnoreCase)
        || line.Contains("two-factor", StringComparison.OrdinalIgnoreCase)
        || line.Contains("2fa", StringComparison.OrdinalIgnoreCase);
}
