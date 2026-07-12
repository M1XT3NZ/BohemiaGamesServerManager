using System.Collections.Concurrent;
using System.Diagnostics;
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

    public Task<ProcessSnapshot> StartAsync(ProcessStartRequest request, CancellationToken cancellationToken)
    {
        if (!File.Exists(request.ExecutablePath))
        {
            throw new FileNotFoundException("Server executable was not found.", request.ExecutablePath);
        }

        Directory.CreateDirectory(request.WorkingDirectory);

        var startInfo = new ProcessStartInfo
        {
            FileName = request.ExecutablePath,
            WorkingDirectory = request.WorkingDirectory,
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
        process.Exited += (_, _) => logger.LogInformation("Server process exited for {ServerId} with code {ExitCode}", request.ServerId, SafeExitCode(process));

        if (!process.Start())
        {
            throw new InvalidOperationException("The server process did not start.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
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
            process.CloseMainWindow();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(gracefulTimeout);
            await process.WaitForExitAsync(timeout.Token);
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
        }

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
                    _processes.TryAdd(server.Id, processById);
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

        consoleBuffer.Append(serverId, line, isError);
        _ = realtimeNotifier.ConsoleLineAsync(serverId, new SteamCmdOutput(DateTimeOffset.UtcNow, line, isError), CancellationToken.None);
    }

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
}
