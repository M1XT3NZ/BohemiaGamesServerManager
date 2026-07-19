using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Collections.Concurrent;
using System.Threading.Channels;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamCmdService(ILogger<SteamCmdService> logger) : ISteamCmdService
{
    private static readonly Uri WindowsDownload = new("https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip");
    private static readonly Uri LinuxDownload = new("https://steamcdn-a.akamaihd.net/client/installer/steamcmd_linux.tar.gz");
    private static readonly Uri MacOsDownload = new("https://steamcdn-a.akamaihd.net/client/installer/steamcmd_osx.tar.gz");
    private static readonly TimeSpan OutputHeartbeatInterval = TimeSpan.FromSeconds(30);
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
            AddLoginArguments(startInfo, request.LoginName, request.Password, request.SteamGuardCode, request.PreferCachedLogin);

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
                    process.ExitCode == 0 ? "SteamCMD operation completed." : FormatExitMessage(process.ExitCode),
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
        var batchRequest = new SteamCmdWorkshopBatchRequest(
            request.ServerId,
            request.SteamCmdDirectory,
            request.WorkshopAppId,
            [request.WorkshopId],
            request.DownloadDirectory,
            request.LoginName,
            request.Password,
            request.SteamGuardCode,
            request.AdditionalArguments);

        await foreach (var output in DownloadWorkshopItemsAsync(batchRequest, cancellationToken))
        {
            yield return output;
        }
    }

    public async IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemsAsync(
        SteamCmdWorkshopBatchRequest request,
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
            AddLoginArguments(startInfo, request.LoginName, request.Password, request.SteamGuardCode, request.PreferCachedLogin);

            foreach (var workshopId in request.WorkshopIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal))
            {
                startInfo.ArgumentList.Add("+workshop_download_item");
                startInfo.ArgumentList.Add(request.WorkshopAppId.ToString());
                startInfo.ArgumentList.Add(workshopId);
                startInfo.ArgumentList.Add("validate");
            }

            foreach (var argument in request.AdditionalArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            startInfo.ArgumentList.Add("+quit");

            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            logger.LogInformation(
                "Starting SteamCMD workshop download for app {WorkshopAppId} with {WorkshopItemCount} item(s)",
                request.WorkshopAppId,
                request.WorkshopIds.Count);

            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            try
            {
                var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
                var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
                var failed = false;
                await foreach (var line in MergeAsync(stdout, stderr, cancellationToken))
                {
                    if (!string.IsNullOrWhiteSpace(request.SteamGuardCode) && RequestsSteamGuardCode(line.Line))
                    {
                        await process.StandardInput.WriteLineAsync(request.SteamGuardCode.Trim().AsMemory(), cancellationToken);
                    }

                    failed |= line.IsError && IsSteamCmdFailure(line.Line);
                    yield return line;
                }

                await process.WaitForExitAsync(cancellationToken);
                failed |= process.ExitCode != 0;
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow,
                    failed
                        ? process.ExitCode == 0
                            ? "SteamCMD workshop operation failed."
                            : FormatExitMessage(process.ExitCode)
                        : "SteamCMD workshop operation completed.",
                    failed);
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

    public async IAsyncEnumerable<SteamCmdOutput> TestLoginAsync(
        SteamCmdLoginTestRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await EnsureInstalledAsync(request.SteamCmdDirectory, cancellationToken);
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

            AddLoginArguments(startInfo, request.LoginName, request.Password, request.SteamGuardCode, preferCachedLogin: false);
            startInfo.ArgumentList.Add("+quit");

            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            logger.LogInformation("Testing SteamCMD login for {LoginName}", SanitizeLoginName(request.LoginName));

            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            try
            {
                var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
                var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
                var failed = false;
                using var steamGuardCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var steamGuardSubmission = request.SteamGuardCodeProvider is null
                    ? null
                    : SubmitSteamGuardCodeWhenAvailableAsync(
                        process,
                        request.SteamGuardCodeProvider,
                        steamGuardCancellation.Token);
                await foreach (var line in MergeAsync(stdout, stderr, cancellationToken))
                {
                    if (!string.IsNullOrWhiteSpace(request.SteamGuardCode) && RequestsSteamGuardCode(line.Line))
                    {
                        await process.StandardInput.WriteLineAsync(request.SteamGuardCode.Trim().AsMemory(), cancellationToken);
                    }

                    failed |= line.IsError && IsSteamCmdFailure(line.Line);
                    yield return line;
                }

                await process.WaitForExitAsync(cancellationToken);
                await steamGuardCancellation.CancelAsync();
                if (steamGuardSubmission is not null)
                {
                    await steamGuardSubmission;
                }

                failed |= process.ExitCode != 0;
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow,
                    failed
                        ? process.ExitCode == 0
                            ? "SteamCMD login test failed."
                            : FormatExitMessage(process.ExitCode)
                        : "SteamCMD login test completed.",
                    failed);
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
        if (IsSteamCmdInstalled(steamCmdDirectory, executable))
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

        var download = OperatingSystem.IsMacOS() ? MacOsDownload : LinuxDownload;
        var tarball = Path.Combine(
            steamCmdDirectory,
            OperatingSystem.IsMacOS() ? "steamcmd_osx.tar.gz" : "steamcmd_linux.tar.gz");
        await using (var stream = await http.GetStreamAsync(download, cancellationToken))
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

    private static async Task SubmitSteamGuardCodeWhenAvailableAsync(
        Process process,
        Func<CancellationToken, Task<string?>> provider,
        CancellationToken cancellationToken)
    {
        try
        {
            var code = await provider(cancellationToken);
            if (!string.IsNullOrWhiteSpace(code) && !process.HasExited)
            {
                await process.StandardInput.WriteLineAsync(code.Trim().AsMemory(), cancellationToken);
                await process.StandardInput.FlushAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static string GetSteamCmdExecutable(string directory) =>
        Path.Combine(directory, OperatingSystem.IsWindows() ? "steamcmd.exe" : "steamcmd.sh");

    private static bool IsSteamCmdInstalled(string directory, string executable)
    {
        if (!File.Exists(executable))
        {
            return false;
        }

        // The Linux archive also contains steamcmd.sh, but that wrapper cannot run
        // on macOS without the native binary supplied by the macOS archive.
        return !OperatingSystem.IsMacOS()
            || File.Exists(Path.Combine(directory, "steamcmd"))
            || File.Exists(Path.Combine(directory, "Steam.AppBundle", "Steam", "Contents", "MacOS", "steamcmd"));
    }

    private static SemaphoreSlim GetDirectoryLock(string directory) =>
        DirectoryLocks.GetOrAdd(Path.GetFullPath(directory), _ => new SemaphoreSlim(1, 1));

    private static void AddLoginArguments(
        ProcessStartInfo startInfo,
        string loginName,
        string? password,
        string? steamGuardCode,
        bool preferCachedLogin)
    {
        var normalizedLogin = string.IsNullOrWhiteSpace(loginName) ? "anonymous" : loginName.Trim();
        startInfo.ArgumentList.Add("+login");
        startInfo.ArgumentList.Add(normalizedLogin);
        if (preferCachedLogin || string.Equals(normalizedLogin, "anonymous", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(password))
        {
            startInfo.ArgumentList.Add(password);
            if (!string.IsNullOrWhiteSpace(steamGuardCode))
            {
                startInfo.ArgumentList.Add(steamGuardCode);
            }
        }
    }

    private static async IAsyncEnumerable<SteamCmdOutput> ReadLinesAsync(
        StreamReader reader,
        bool isError,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new byte[256];
        var decoder = reader.CurrentEncoding.GetDecoder();
        var chars = new char[reader.CurrentEncoding.GetMaxCharCount(buffer.Length)];
        while (!cancellationToken.IsCancellationRequested)
        {
            var length = await reader.BaseStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (length == 0)
            {
                yield break;
            }

            var charCount = decoder.GetChars(buffer.AsSpan(0, length), chars, flush: false);
            var chunk = new string(chars, 0, charCount)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');

            foreach (var line in chunk.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var failed = IsSteamCmdFailure(line);
                var sanitized = Sanitize(line);
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, sanitized, isError || failed || IsSteamCmdFailure(sanitized));
            }
        }
    }

    private static async IAsyncEnumerable<SteamCmdOutput> MergeAsync(
        IAsyncEnumerable<SteamCmdOutput> left,
        IAsyncEnumerable<SteamCmdOutput> right,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<SteamCmdOutput>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        var remaining = 2;

        _ = Task.Run(() => PumpAsync(left), cancellationToken);
        _ = Task.Run(() => PumpAsync(right), cancellationToken);

        var lastOutputAt = DateTimeOffset.UtcNow;
        while (!cancellationToken.IsCancellationRequested)
        {
            var waitForOutput = channel.Reader.WaitToReadAsync(cancellationToken).AsTask();
            var waitForHeartbeat = Task.Delay(OutputHeartbeatInterval, cancellationToken);
            var completed = await Task.WhenAny(waitForOutput, waitForHeartbeat);
            if (completed == waitForHeartbeat)
            {
                if (!channel.Reader.Completion.IsCompleted
                    && DateTimeOffset.UtcNow - lastOutputAt >= OutputHeartbeatInterval)
                {
                    lastOutputAt = DateTimeOffset.UtcNow;
                    yield return new SteamCmdOutput(lastOutputAt, "SteamCMD is still running; waiting for more output.", false);
                }

                continue;
            }

            if (!await waitForOutput)
            {
                break;
            }

            while (channel.Reader.TryRead(out var item))
            {
                lastOutputAt = item.Timestamp;
                yield return item;
            }
        }

        await channel.Reader.Completion.WaitAsync(cancellationToken);

        async Task PumpAsync(IAsyncEnumerable<SteamCmdOutput> source)
        {
            try
            {
                await foreach (var item in source.WithCancellation(cancellationToken))
                {
                    await channel.Writer.WriteAsync(item, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                channel.Writer.TryComplete(ex);
                return;
            }
            finally
            {
                if (Interlocked.Decrement(ref remaining) == 0)
                {
                    channel.Writer.TryComplete();
                }
            }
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

        if (line.Contains("password", StringComparison.OrdinalIgnoreCase)
            && (line.Contains("invalid", StringComparison.OrdinalIgnoreCase)
                || line.Contains("incorrect", StringComparison.OrdinalIgnoreCase)
                || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
                || line.Contains("failure", StringComparison.OrdinalIgnoreCase)))
        {
            return "Steam password was rejected.";
        }

        return line.Contains("password", StringComparison.OrdinalIgnoreCase)
            || line.Contains("token", StringComparison.OrdinalIgnoreCase)
                ? "[redacted]"
                : line;
    }

    private static bool RequestsSteamGuardCode(string line) =>
        line.Contains("steam guard", StringComparison.OrdinalIgnoreCase)
        || line.Contains("two-factor", StringComparison.OrdinalIgnoreCase)
        || line.Contains("2fa", StringComparison.OrdinalIgnoreCase)
        || line.Contains("check your email", StringComparison.OrdinalIgnoreCase)
        || line.Contains("this computer has not been authenticated", StringComparison.OrdinalIgnoreCase)
        || line.Contains("auth code", StringComparison.OrdinalIgnoreCase)
        || line.Contains("enter the code", StringComparison.OrdinalIgnoreCase);

    private static bool IsSteamCmdFailure(string line) =>
        line.Contains("ERROR!", StringComparison.OrdinalIgnoreCase)
        || line.Contains(" failed", StringComparison.OrdinalIgnoreCase)
        || line.Contains("failed ", StringComparison.OrdinalIgnoreCase)
        || line.Contains("failure", StringComparison.OrdinalIgnoreCase);

    private static string FormatExitMessage(int exitCode) =>
        exitCode == 7
            ? "SteamCMD exited with code 7 after updating or relaunching itself. This is retryable on a fresh SteamCMD folder."
            : $"SteamCMD exited with code {exitCode}.";

    private static string SanitizeLoginName(string loginName) =>
        string.IsNullOrWhiteSpace(loginName) ? "anonymous" : loginName.Trim();
}
