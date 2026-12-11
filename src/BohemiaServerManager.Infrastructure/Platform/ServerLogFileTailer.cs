using System.Text;

namespace BohemiaServerManager.Infrastructure.Platform;

/// <summary>
/// Follows the console log a Bohemia dedicated server writes to disk.
/// Arma 3 and DayZ servers print nothing to stdout on Windows: their console goes to an
/// .rpt file in the profiles folder, and Arma Reforger writes logs/&lt;session&gt;/console.log.
/// </summary>
internal sealed class ServerLogFileTailer : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private const int MaximumChunkBytes = 256 * 1024;

    private readonly IReadOnlyList<string> _directories;
    private readonly DateTime _notBeforeUtc;
    private readonly int _backlogLines;
    private readonly Action<string> _onLine;
    private readonly Func<bool> _isSuppressed;
    private readonly CancellationTokenSource _cts = new();

    private string? _currentPath;
    private long _position;
    private readonly StringBuilder _partial = new();

    public ServerLogFileTailer(
        IEnumerable<string?> directories,
        DateTime notBeforeUtc,
        int backlogLines,
        Action<string> onLine,
        Func<bool> isSuppressed)
    {
        _directories = directories
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetFullPath(x!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _notBeforeUtc = notBeforeUtc;
        _backlogLines = backlogLines;
        _onLine = onLine;
        _isSuppressed = isSuppressed;
        _ = Task.Run(RunAsync);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task RunAsync()
    {
        var token = _cts.Token;
        var first = true;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_isSuppressed())
                {
                    return;
                }

                var candidate = FindLogFile();
                if (candidate is not null && !string.Equals(candidate, _currentPath, StringComparison.OrdinalIgnoreCase))
                {
                    FlushPartial();
                    _currentPath = candidate;
                    _position = 0;
                    if (first && _backlogLines > 0)
                    {
                        EmitBacklog(candidate);
                    }
                }

                first = false;
                if (_currentPath is not null)
                {
                    ReadNewContent(_currentPath);
                }
            }
            catch (IOException)
            {
                // The server may be rotating or locking the file; try again on the next poll.
            }
            catch (UnauthorizedAccessException)
            {
            }

            try
            {
                await Task.Delay(PollInterval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private string? FindLogFile()
    {
        FileInfo? best = null;
        var bestRank = int.MaxValue;
        foreach (var directory in _directories)
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in EnumerateCandidates(directory))
            {
                var rank = Rank(file.Name);
                if (rank == int.MaxValue || file.LastWriteTimeUtc < _notBeforeUtc)
                {
                    continue;
                }

                if (best is null || rank < bestRank || (rank == bestRank && file.LastWriteTimeUtc > best.LastWriteTimeUtc))
                {
                    best = file;
                    bestRank = rank;
                }
            }
        }

        return best?.FullName;
    }

    private static IEnumerable<FileInfo> EnumerateCandidates(string directory)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = 2,
            IgnoreInaccessible = true
        };

        return new DirectoryInfo(directory).EnumerateFiles("*", options);
    }

    // Lower is better: the server's own console log beats any other log in the same folders.
    private static int Rank(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".rpt", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (fileName.Equals("console.log", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (extension.Equals(".log", StringComparison.OrdinalIgnoreCase)
            && fileName.Contains("console", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return int.MaxValue;
    }

    private void EmitBacklog(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = Math.Max(0, stream.Length - MaximumChunkBytes);
        stream.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = reader.ReadToEnd().Split('\n');
        _position = stream.Length;

        // The last element is an unterminated line (or empty); keep it for the next read.
        var complete = lines.Length - 1;
        if (start > 0 && complete > 0)
        {
            // The first line was cut by the seek.
            lines = lines[1..];
            complete--;
        }

        foreach (var line in lines.Take(complete).TakeLast(_backlogLines))
        {
            Emit(line);
        }

        _partial.Append(lines[^1]);
    }

    private void ReadNewContent(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length < _position)
        {
            // Truncated or replaced in place.
            _position = 0;
            _partial.Clear();
        }

        if (stream.Length == _position)
        {
            return;
        }

        stream.Seek(_position, SeekOrigin.Begin);
        var buffer = new byte[(int)Math.Min(MaximumChunkBytes, stream.Length - _position)];
        var read = stream.Read(buffer, 0, buffer.Length);
        if (read <= 0)
        {
            return;
        }

        // Only consume up to the last newline so multi-byte characters and lines never split.
        var lastNewline = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
        if (lastNewline < 0)
        {
            if (read == buffer.Length)
            {
                lastNewline = read - 1; // A single enormous line: emit what we have.
            }
            else
            {
                return; // Wait for the line to finish.
            }
        }

        var text = Encoding.UTF8.GetString(buffer, 0, lastNewline + 1);
        if (_position == 0 && text.Length > 0 && text[0] == '﻿')
        {
            text = text[1..];
        }

        _position += lastNewline + 1;
        _partial.Append(text);
        var all = _partial.ToString();
        _partial.Clear();
        var lines = all.Split('\n');
        foreach (var line in lines.Take(lines.Length - 1))
        {
            Emit(line);
        }

        _partial.Append(lines[^1]);
    }

    private void FlushPartial()
    {
        if (_partial.Length > 0)
        {
            Emit(_partial.ToString());
            _partial.Clear();
        }
    }

    private void Emit(string line)
    {
        var trimmed = line.TrimEnd('\r');
        if (trimmed.Length > 0)
        {
            _onLine(trimmed);
        }
    }
}
