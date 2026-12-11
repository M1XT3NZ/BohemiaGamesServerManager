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
            var useCachedLogin = ResolveCachedLogin(request.SteamCmdDirectory, request.LoginName, request.Password, request.PreferCachedLogin);
            AddLoginArguments(startInfo, request.LoginName, request.Password, request.SteamGuardCode, useCachedLogin);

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

            var consoleLogOffset = GetConsoleLogLength(request.SteamCmdDirectory);
            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            if (request.PreferCachedLogin && !useCachedLogin)
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, CachedLoginMissingMessage, false);
            }

            CloseInputIfUnused(process, request.SteamGuardCode);
            var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
            var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
            var live = TailConsoleLogAsync(request.SteamCmdDirectory, consoleLogOffset, process, cancellationToken);
            try
            {
                await foreach (var line in MergeAsync(stdout, stderr, live, cancellationToken))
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
            var useCachedLogin = ResolveCachedLogin(request.SteamCmdDirectory, request.LoginName, request.Password, request.PreferCachedLogin);
            AddLoginArguments(startInfo, request.LoginName, request.Password, request.SteamGuardCode, useCachedLogin);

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

            var consoleLogOffset = GetConsoleLogLength(request.SteamCmdDirectory);
            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            if (request.PreferCachedLogin && !useCachedLogin)
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, CachedLoginMissingMessage, false);
            }

            CloseInputIfUnused(process, request.SteamGuardCode);
            try
            {
                var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
                var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
                var live = TailConsoleLogAsync(request.SteamCmdDirectory, consoleLogOffset, process, cancellationToken);
                var failed = false;
                await foreach (var line in MergeAsync(stdout, stderr, live, cancellationToken))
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

            var consoleLogOffset = GetConsoleLogLength(request.SteamCmdDirectory);
            if (!process.Start())
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD failed to start.", true);
                yield break;
            }

            try
            {
                var stdout = ReadLinesAsync(process.StandardOutput, false, cancellationToken);
                var stderr = ReadLinesAsync(process.StandardError, true, cancellationToken);
                var live = TailConsoleLogAsync(request.SteamCmdDirectory, consoleLogOffset, process, cancellationToken);
                var failed = false;
                using var steamGuardCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var steamGuardSubmission = request.SteamGuardCodeProvider is null
                    ? null
                    : SubmitSteamGuardCodeWhenAvailableAsync(
                        process,
                        request.SteamGuardCodeProvider,
                        steamGuardCancellation.Token);
                await foreach (var line in MergeAsync(stdout, stderr, live, cancellationToken))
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

    private const string CachedLoginMissingMessage =
        "SteamCMD has no saved login in this folder; signing in with the stored password instead.";

    /// <summary>
    /// A cached login only works while SteamCMD still holds the token in config/config.vdf.
    /// SteamCMD drops it on its own (self-updates, expired tokens); without it, "+login user"
    /// makes SteamCMD prompt for a password on the console and wait forever.
    /// </summary>
    private static bool ResolveCachedLogin(string steamCmdDirectory, string loginName, string? password, bool preferCachedLogin)
    {
        if (!preferCachedLogin)
        {
            return false;
        }

        return HasCachedLogin(steamCmdDirectory) || string.IsNullOrWhiteSpace(password);
    }

    private static bool HasCachedLogin(string steamCmdDirectory)
    {
        try
        {
            var config = Path.Combine(steamCmdDirectory, "config", "config.vdf");
            return File.Exists(config)
                && File.ReadAllText(config).Contains("\"ConnectCache\"", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return true; // Locked or unreadable: keep the caller's choice.
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    // With nothing to type, close stdin: a password prompt or a failed login then ends SteamCMD
    // (it drops to its interactive "Steam>" prompt on failure) instead of hanging the operation.
    private static void CloseInputIfUnused(Process process, string? steamGuardCode)
    {
        if (string.IsNullOrWhiteSpace(steamGuardCode))
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }
    }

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
        var pending = new StringBuilder();
        while (!cancellationToken.IsCancellationRequested)
        {
            var length = await reader.BaseStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (length == 0)
            {
                if (pending.Length > 0)
                {
                    yield return CreateLine(pending.ToString(), isError);
                }

                yield break;
            }

            var charCount = decoder.GetChars(buffer.AsSpan(0, length), chars, flush: false);
            pending.Append(chars, 0, charCount);
            var text = pending.ToString()
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
            pending.Clear();

            // Reads arrive in arbitrary chunks; only complete lines are emitted, so a line such as
            // "Success! App '233780' fully installed." is never split in two.
            var parts = text.Split('\n');
            for (var i = 0; i < parts.Length - 1; i++)
            {
                if (!string.IsNullOrWhiteSpace(parts[i]))
                {
                    yield return CreateLine(parts[i], isError);
                }
            }

            var tail = parts[^1];
            // Prompts ("Steam Guard code:", "password:") never end with a newline: emit them now.
            if (tail.Length > MaximumPendingLineLength || IsPrompt(tail))
            {
                yield return CreateLine(tail, isError);
            }
            else
            {
                pending.Append(tail);
            }
        }
    }

    private const int MaximumPendingLineLength = 4096;
    private static readonly TimeSpan ConsoleLogPollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly System.Text.RegularExpressions.Regex ConsoleLogTimestamp =
        new(@"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\]\s?", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static string GetConsoleLogPath(string steamCmdDirectory) =>
        Path.Combine(steamCmdDirectory, "logs", "console_log.txt");

    private static long GetConsoleLogLength(string steamCmdDirectory)
    {
        try
        {
            var info = new FileInfo(GetConsoleLogPath(steamCmdDirectory));
            return info.Exists ? info.Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>
    /// SteamCMD block-buffers stdout when it is redirected, so progress ("Update state ...")
    /// only arrives when it exits. It writes the same lines to logs/console_log.txt as they
    /// happen, so follow that file for a live view while the process runs.
    /// </summary>
    private static async IAsyncEnumerable<SteamCmdOutput> TailConsoleLogAsync(
        string steamCmdDirectory,
        long offset,
        Process process,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var path = GetConsoleLogPath(steamCmdDirectory);
        var position = offset;
        var pending = new StringBuilder();
        var finalPass = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (process.HasExited)
            {
                finalPass = true;
            }

            var chunk = ReadConsoleLogChunk(path, ref position);
            if (chunk.Length > 0)
            {
                pending.Append(chunk);
                var text = pending.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
                pending.Clear();
                var parts = text.Split('\n');
                for (var i = 0; i < parts.Length - 1; i++)
                {
                    var line = ConsoleLogTimestamp.Replace(parts[i], "");
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        yield return CreateLine(line, isError: false);
                    }
                }

                var tail = ConsoleLogTimestamp.Replace(parts[^1], "");
                if (IsPrompt(tail))
                {
                    yield return CreateLine(tail, isError: false);
                }
                else
                {
                    pending.Append(parts[^1]);
                }
            }

            if (finalPass)
            {
                yield break;
            }

            try
            {
                await Task.Delay(ConsoleLogPollInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    private static string ReadConsoleLogChunk(string path, ref long position)
    {
        try
        {
            if (!File.Exists(path))
            {
                return "";
            }

            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < position)
            {
                position = 0; // Rotated or truncated.
            }

            if (stream.Length == position)
            {
                return "";
            }

            stream.Seek(position, SeekOrigin.Begin);
            var buffer = new byte[Math.Min(stream.Length - position, 1024 * 1024)];
            var read = stream.Read(buffer, 0, buffer.Length);
            // Stop at the last complete UTF-8 line so a character is never split.
            var end = Array.LastIndexOf(buffer, (byte)'\n', Math.Max(0, read - 1));
            if (end < 0)
            {
                return "";
            }

            position += end + 1;
            return Encoding.UTF8.GetString(buffer, 0, end + 1);
        }
        catch (IOException)
        {
            return "";
        }
        catch (UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static bool IsPrompt(string text)
    {
        var trimmed = text.TrimEnd();
        return trimmed.EndsWith(':') || RequestsSteamGuardCode(trimmed);
    }

    private static SteamCmdOutput CreateLine(string raw, bool isError)
    {
        var line = raw.Trim();
        var sanitized = Sanitize(line);
        return new SteamCmdOutput(DateTimeOffset.UtcNow, sanitized, isError || IsSteamCmdFailure(line) || IsSteamCmdFailure(sanitized));
    }

    private static async IAsyncEnumerable<SteamCmdOutput> MergeAsync(
        IAsyncEnumerable<SteamCmdOutput> left,
        IAsyncEnumerable<SteamCmdOutput> right,
        IAsyncEnumerable<SteamCmdOutput> live,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The same line reaches us twice: live from console_log.txt and, when SteamCMD exits,
        // again from its buffered stdout. Whichever copy comes first is shown; the other is dropped.
        var seen = new Dictionary<string, int>[] { new(StringComparer.Ordinal), new(StringComparer.Ordinal) };
        var seenSync = new object();
        var channel = Channel.CreateUnbounded<SteamCmdOutput>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        var remaining = 3;

        _ = Task.Run(() => PumpAsync(left, 0), cancellationToken);
        _ = Task.Run(() => PumpAsync(right, 0), cancellationToken);
        _ = Task.Run(() => PumpAsync(live, 1), cancellationToken);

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

        bool IsDuplicate(SteamCmdOutput item, int origin)
        {
            lock (seenSync)
            {
                var other = seen[1 - origin];
                if (other.TryGetValue(item.Line, out var count) && count > 0)
                {
                    other[item.Line] = count - 1;
                    return true;
                }

                seen[origin][item.Line] = seen[origin].GetValueOrDefault(item.Line) + 1;
                return false;
            }
        }

        async Task PumpAsync(IAsyncEnumerable<SteamCmdOutput> source, int origin)
        {
            try
            {
                await foreach (var item in source.WithCancellation(cancellationToken))
                {
                    if (!IsDuplicate(item, origin))
                    {
                        await channel.Writer.WriteAsync(item, cancellationToken);
                    }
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
