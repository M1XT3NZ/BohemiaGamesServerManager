using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Platform;

public sealed class LocalProcessManager(
    IServerConsoleBuffer consoleBuffer,
    IRealtimeNotifier realtimeNotifier,
    ILogger<LocalProcessManager> logger) : IProcessManager
{
    private readonly ConcurrentDictionary<Guid, Process> _processes = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _startTimes = new();
    private readonly ConcurrentDictionary<Guid, TimeSpan> _lastCpu = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastSample = new();
    private readonly ConcurrentDictionary<Guid, ServerLogFileTailer> _tailers = new();
    private readonly ConcurrentDictionary<Guid, bool> _hasStdout = new();
    private readonly ConcurrentDictionary<Guid, int> _tailerProcessIds = new();

    public Task<ProcessSnapshot> StartAsync(ProcessStartRequest request, CancellationToken cancellationToken)
    {
        var executablePath = Path.GetFullPath(request.ExecutablePath);
        var workingDirectory = Path.GetFullPath(request.WorkingDirectory);
        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException($"Server executable was not found: {executablePath}", executablePath);
        }

        Directory.CreateDirectory(workingDirectory);
        if (!Directory.Exists(workingDirectory))
        {
            throw new DirectoryNotFoundException($"Server working directory was not found: {workingDirectory}");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in request.EnvironmentVariables)
        {
            startInfo.Environment[key] = value;
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        process.OutputDataReceived += (_, args) => HandleOutput(request.ServerId, args.Data, false);
        process.ErrorDataReceived += (_, args) => HandleOutput(request.ServerId, args.Data, true);
        process.Exited += (_, _) =>
        {
            logger.LogInformation("Server process exited for {ServerId} with code {ExitCode}", request.ServerId, SafeExitCode(process));
            // Give the tailer a moment to pick up the server's last lines.
            _ = Task.Delay(TimeSpan.FromSeconds(3)).ContinueWith(_ => StopTailing(request.ServerId, process.Id));
        };

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("The server process did not start.");
            }
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"The server process could not be started. Check permissions and executable path: {executablePath}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException($"The server executable is not accessible: {executablePath}", ex);
        }

        try
        {
            ApplyProcessOptions(process, request);
        }
        catch
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Preserve the original option failure.
            }

            throw;
        }

        _hasStdout[request.ServerId] = false;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        StartTailing(request.ServerId, process.Id, request.LogDirectories ?? [workingDirectory], DateTime.UtcNow.AddSeconds(-5), backlogLines: 0);
        _processes.AddOrUpdate(request.ServerId, process, (_, existing) =>
        {
            try { existing.Dispose(); } catch { }
            return process;
        });
        _startTimes[request.ServerId] = DateTimeOffset.UtcNow;

        return Task.FromResult(CreateSnapshot(request.ServerId, process));
    }

    public async Task StopAsync(Guid serverId, TimeSpan gracefulTimeout, CancellationToken cancellationToken)
    {
        if (!_processes.TryGetValue(serverId, out var process) || process.HasExited)
        {
            return;
        }

        try
        {
            if (!process.CloseMainWindow())
            {
                logger.LogInformation("Server process {ServerId} has no main window; waiting before forced termination.", serverId);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(gracefulTimeout);
            await process.WaitForExitAsync(timeout.Token);
            _processes.TryRemove(serverId, out _);
        }
        catch (OperationCanceledException)
        {
            await KillAsync(serverId, cancellationToken);
        }
    }

    public Task KillAsync(Guid serverId, CancellationToken cancellationToken)
    {
        if (_processes.TryGetValue(serverId, out var process) && !process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            _processes.TryRemove(serverId, out _);
        }

        StopTailing(serverId);
        return Task.CompletedTask;
    }

    public Task<ProcessSnapshot?> GetSnapshotAsync(GameServer server, CancellationToken cancellationToken)
    {
        if (_processes.TryGetValue(server.Id, out var process))
        {
            if (process.HasExited)
            {
                return Task.FromResult<ProcessSnapshot?>(CreateSnapshot(server.Id, process));
            }

            return Task.FromResult<ProcessSnapshot?>(CreateSnapshot(server.Id, process));
        }

        if (server.LastKnownProcessId is { } pid)
        {
            try
            {
                var processById = Process.GetProcessById(pid);
                if (!processById.HasExited)
                {
                    if (_processes.TryAdd(server.Id, processById))
                    {
                        // Re-attached after a manager restart: stdout is gone, so follow the log file.
                        _hasStdout[server.Id] = false;
                        StartTailing(server.Id, processById.Id, [server.ProfileDirectory, server.WorkingDirectory], DateTime.MinValue, backlogLines: 200);
                    }

                    return Task.FromResult<ProcessSnapshot?>(CreateSnapshot(server.Id, processById));
                }
            }
            catch
            {
                return Task.FromResult<ProcessSnapshot?>(null);
            }
        }

        return Task.FromResult<ProcessSnapshot?>(null);
    }

    private void HandleOutput(Guid serverId, string? line, bool isError)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        _hasStdout[serverId] = true;
        PublishLine(serverId, line, isError);
    }

    private void PublishLine(Guid serverId, string line, bool isError)
    {
        consoleBuffer.Append(serverId, line, isError);
        _ = realtimeNotifier.ConsoleLineAsync(serverId, new SteamCmdOutput(DateTimeOffset.UtcNow, line, isError), CancellationToken.None);
    }

    private void StartTailing(Guid serverId, int processId, IEnumerable<string?> directories, DateTime notBeforeUtc, int backlogLines)
    {
        var tailer = new ServerLogFileTailer(
            directories,
            notBeforeUtc,
            backlogLines,
            line => PublishLine(serverId, line, IsErrorLine(line)),
            // A server that writes to stdout already feeds the console; don't double it.
            () => _hasStdout.GetValueOrDefault(serverId));
        _tailerProcessIds[serverId] = processId;
        if (_tailers.TryGetValue(serverId, out var previous))
        {
            previous.Dispose();
        }

        _tailers[serverId] = tailer;
    }

    private void StopTailing(Guid serverId, int? processId = null)
    {
        if (processId is not null && _tailerProcessIds.GetValueOrDefault(serverId) != processId)
        {
            return; // A newer process owns the tailer now.
        }

        if (_tailers.TryRemove(serverId, out var tailer))
        {
            tailer.Dispose();
        }
    }

    private static bool IsErrorLine(string line) =>
        line.Contains("error", StringComparison.OrdinalIgnoreCase)
        && !line.Contains("0 error", StringComparison.OrdinalIgnoreCase);

    private ProcessSnapshot CreateSnapshot(Guid serverId, Process process)
    {
        var now = DateTimeOffset.UtcNow;
        var cpuPercent = 0d;
        try
        {
            var totalCpu = process.TotalProcessorTime;
            if (_lastCpu.TryGetValue(serverId, out var previousCpu) && _lastSample.TryGetValue(serverId, out var previousSample))
            {
                var cpuDelta = (totalCpu - previousCpu).TotalMilliseconds;
                var wallDelta = (now - previousSample).TotalMilliseconds;
                if (wallDelta > 0)
                {
                    cpuPercent = Math.Clamp(cpuDelta / wallDelta / Environment.ProcessorCount * 100d, 0d, 100d);
                }
            }

            _lastCpu[serverId] = totalCpu;
            _lastSample[serverId] = now;
        }
        catch
        {
            cpuPercent = 0d;
        }

        return new ProcessSnapshot(
            process.Id,
            !process.HasExited,
            cpuPercent,
            process.HasExited ? 0 : process.WorkingSet64,
            process.HasExited ? 0 : process.Threads.Count,
            _startTimes.GetValueOrDefault(serverId),
            process.HasExited ? SafeExitCode(process) : null);
    }

    private static int? SafeExitCode(Process process)
    {
        try { return process.ExitCode; }
        catch { return null; }
    }

    private void ApplyProcessOptions(Process process, ProcessStartRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Priority))
        {
            try
            {
                process.PriorityClass = ParsePriority(request.Priority);
            }
            catch (PlatformNotSupportedException ex)
            {
                logger.LogWarning(ex, "Process priority is not supported on this platform for {ServerId}.", request.ServerId);
            }
            catch (Win32Exception ex)
            {
                throw new InvalidOperationException($"Process priority '{request.Priority}' could not be applied. Check service account permissions.", ex);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.CpuAffinity))
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                logger.LogWarning("CPU affinity is not supported on this platform for {ServerId}.", request.ServerId);
                return;
            }

            try
            {
                process.ProcessorAffinity = new IntPtr(ParseCpuAffinityMask(request.CpuAffinity));
            }
            catch (PlatformNotSupportedException ex)
            {
                logger.LogWarning(ex, "CPU affinity is not supported on this platform for {ServerId}.", request.ServerId);
            }
            catch (Win32Exception ex)
            {
                throw new InvalidOperationException($"CPU affinity '{request.CpuAffinity}' could not be applied. Check service account permissions.", ex);
            }
        }
    }

    public static ProcessPriorityClass ParsePriority(string priority) =>
        priority.Trim().ToLowerInvariant() switch
        {
            "idle" => ProcessPriorityClass.Idle,
            "belownormal" or "below normal" => ProcessPriorityClass.BelowNormal,
            "normal" => ProcessPriorityClass.Normal,
            "abovenormal" or "above normal" => ProcessPriorityClass.AboveNormal,
            "high" => ProcessPriorityClass.High,
            "realtime" or "real time" => ProcessPriorityClass.RealTime,
            _ => throw new InvalidOperationException("Process priority must be Idle, BelowNormal, Normal, AboveNormal, High, or RealTime.")
        };

    public static long ParseCpuAffinityMask(string affinity)
    {
        var value = affinity.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hexMask)
            && hexMask > 0)
        {
            return hexMask;
        }

        if (!value.Contains(',', StringComparison.Ordinal) && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mask) && mask > 0)
        {
            return mask;
        }

        long result = 0;
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var core)
                || core < 0
                || core >= Environment.ProcessorCount
                || core >= 63)
            {
                throw new InvalidOperationException($"CPU affinity core '{part}' is invalid for this host.");
            }

            result |= 1L << core;
        }

        if (result <= 0)
        {
            throw new InvalidOperationException("CPU affinity must be a positive mask such as 3, 0x3, or a core list such as 0,1.");
        }

        return result;
    }
}
