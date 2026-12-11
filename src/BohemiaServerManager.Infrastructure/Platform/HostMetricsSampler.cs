using System.Globalization;
using System.Runtime.InteropServices;

namespace BohemiaServerManager.Infrastructure.Platform;

public sealed record HostMetricsSample(double CpuPercent, double MemoryPercent, double DiskPercent);

/// <summary>
/// Whole-machine load for the dashboard: CPU across all cores, physical memory in use,
/// and used space on the drive that holds the servers. Windows uses Win32 calls,
/// Linux reads /proc; anything unavailable reports 0.
/// </summary>
public sealed class HostMetricsSampler
{
    private static readonly TimeSpan FreshSampleWindow = TimeSpan.FromSeconds(30);
    private readonly object _sync = new();
    private (ulong Idle, ulong Total)? _lastCpu;
    private DateTimeOffset _lastCpuAt;

    public async Task<HostMetricsSample> SampleAsync(string? diskPath, CancellationToken cancellationToken)
    {
        return new HostMetricsSample(await SampleCpuAsync(cancellationToken), SampleMemory(), SampleDisk(diskPath));
    }

    private async Task<double> SampleCpuAsync(CancellationToken cancellationToken)
    {
        (ulong Idle, ulong Total)? previous;
        lock (_sync)
        {
            previous = DateTimeOffset.UtcNow - _lastCpuAt <= FreshSampleWindow ? _lastCpu : null;
        }

        if (previous is null)
        {
            // No recent baseline: take one and measure over a short interval.
            previous = ReadCpuTimes();
            await Task.Delay(250, cancellationToken);
        }

        var current = ReadCpuTimes();
        lock (_sync)
        {
            _lastCpu = current;
            _lastCpuAt = DateTimeOffset.UtcNow;
        }

        if (previous is not { } before || current is not { } after || after.Total <= before.Total)
        {
            return 0;
        }

        var total = after.Total - before.Total;
        var idle = after.Idle - before.Idle;
        return Math.Clamp((1d - (double)idle / total) * 100d, 0d, 100d);
    }

    private static (ulong Idle, ulong Total)? ReadCpuTimes()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Kernel time already includes idle time.
                return GetSystemTimes(out var idle, out var kernel, out var user)
                    ? (idle, kernel + user)
                    : null;
            }

            if (OperatingSystem.IsLinux())
            {
                var fields = File.ReadLines("/proc/stat").First()
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Skip(1)
                    .Select(x => ulong.Parse(x, CultureInfo.InvariantCulture))
                    .ToArray();
                var idleTime = fields[3] + (fields.Length > 4 ? fields[4] : 0); // idle + iowait
                return (idleTime, fields.Aggregate(0UL, (sum, x) => sum + x));
            }
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException or InvalidOperationException)
        {
        }

        return null;
    }

    private static double SampleMemory()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                return GlobalMemoryStatusEx(ref status) ? status.MemoryLoad : 0;
            }

            if (OperatingSystem.IsLinux())
            {
                var values = File.ReadLines("/proc/meminfo")
                    .Select(x => x.Split(':', 2))
                    .Where(x => x.Length == 2)
                    .ToDictionary(x => x[0].Trim(), x => ulong.Parse(x[1].Trim().Split(' ')[0], CultureInfo.InvariantCulture));
                if (values.TryGetValue("MemTotal", out var total) && total > 0 && values.TryGetValue("MemAvailable", out var available))
                {
                    return Math.Clamp((1d - (double)available / total) * 100d, 0d, 100d);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
        }

        return 0;
    }

    private static double SampleDisk(string? path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? AppContext.BaseDirectory : path));
            if (string.IsNullOrEmpty(root))
            {
                return 0;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady && drive.TotalSize > 0
                ? Math.Clamp((1d - (double)drive.AvailableFreeSpace / drive.TotalSize) * 100d, 0d, 100d)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }
}
