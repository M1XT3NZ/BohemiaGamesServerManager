using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.EntityFrameworkCore;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private void EnsureServerChangedSubscription()
    {
        if (_subscribedServerChangedId == Id)
        {
            return;
        }

        _serverChangedSubscription?.Dispose();
        _serverChangedSubscription = RealtimeNotifier.SubscribeServerChanged(Id, _ => QueueLiveRefresh());
        _subscribedServerChangedId = Id;
    }

    private void QueueLiveRefresh()
    {
        if (_liveRefreshQueued || _disposed)
        {
            return;
        }

        _liveRefreshQueued = true;
        _ = InvokeAsync(async () =>
        {
            try
            {
                await LoadLiveStateAsync();
                StateHasChanged();
            }
            finally
            {
                _liveRefreshQueued = false;
            }
        });
    }

    private async Task LoadLiveStateAsync()
    {
        var liveServer = await DbContext.GameServers
            .AsNoTracking()
            .Where(x => x.Id == Id)
            .Select(x => new
            {
                x.RuntimeState,
                x.UpdateStatus,
                x.LastKnownProcessId,
                x.CurrentPlayers,
                x.MaxPlayers,
                x.CurrentMapOrMission,
                x.StartedAt,
                x.LastCrashAt,
                x.LastCleanShutdownAt,
                x.LastSuccessfulStartAt,
                x.InstalledBuildId,
                x.AvailableBuildId
            })
            .FirstOrDefaultAsync();

        if (_server is null || liveServer is null)
        {
            return;
        }

        _server.RuntimeState = liveServer.RuntimeState;
        _server.UpdateStatus = liveServer.UpdateStatus;
        _server.LastKnownProcessId = liveServer.LastKnownProcessId;
        _server.CurrentPlayers = liveServer.CurrentPlayers;
        _server.MaxPlayers = liveServer.MaxPlayers;
        _server.CurrentMapOrMission = liveServer.CurrentMapOrMission;
        _server.StartedAt = liveServer.StartedAt;
        _server.LastCrashAt = liveServer.LastCrashAt;
        _server.LastCleanShutdownAt = liveServer.LastCleanShutdownAt;
        _server.LastSuccessfulStartAt = liveServer.LastSuccessfulStartAt;
        _server.InstalledBuildId = liveServer.InstalledBuildId;
        _server.AvailableBuildId = liveServer.AvailableBuildId;

        var metricRows = await DbContext.ServerMetrics
            .AsNoTracking()
            .Where(x => x.GameServerId == Id)
            .ToListAsync();
        _latestMetric = metricRows.OrderByDescending(x => x.ObservedAt).FirstOrDefault();
        await LoadMetricHistoryAsync();
        await LoadHistoryAsync();
    }

    private async Task SetMetricRangeAsync(TimeSpan range)
    {
        _metricRange = range;
        await LoadMetricHistoryAsync();
    }

    private async Task LoadMetricHistoryAsync()
    {
        _metricRows = (await MetricHistoryService.GetHistoryAsync(Id, _metricRange, CancellationToken.None)).ToList();

        var sampled = Downsample(_metricRows, 40);
        _cpuChartSeries =
        [
            new ChartSeries<double> { Name = "CPU", Data = sampled.Select(x => Math.Round(x.CpuPercent, 1)).ToArray() }
        ];
        _memoryChartSeries =
        [
            new ChartSeries<double> { Name = "Memory", Data = sampled.Select(x => Math.Round(x.MemoryBytes / 1024d / 1024d, 1)).ToArray() }
        ];
        _playerChartSeries =
        [
            new ChartSeries<double> { Name = "Players", Data = sampled.Select(x => (double)x.PlayerCount).ToArray() }
        ];
        _healthChartSeries =
        [
            new ChartSeries<double> { Name = "Query", Data = sampled.Select(x => x.QueryResponding ? 1d : 0d).ToArray() },
            new ChartSeries<double> { Name = "RCON", Data = sampled.Select(x => x.RconResponding ? 1d : 0d).ToArray() }
        ];
    }

    private static IReadOnlyList<ServerMetric> Downsample(IReadOnlyList<ServerMetric> rows, int maximumPoints)
    {
        if (rows.Count <= maximumPoints)
        {
            return rows;
        }

        var result = new List<ServerMetric>(maximumPoints);
        for (var i = 0; i < maximumPoints; i++)
        {
            var index = (int)Math.Round(i * (rows.Count - 1d) / (maximumPoints - 1d));
            result.Add(rows[index]);
        }

        return result;
    }

    private void LoadConsole()
    {
        _console = ConsoleBuffer.GetRecent(Id, _consoleLimit).ToList();
        _pendingConsoleLines = 0;
        RebuildFilteredConsole();
        QueueConsoleRefresh();
    }

    private void LoadSteamCmdConsole()
    {
        _steamCmdConsole = SteamCmdConsoleBuffer.GetRecent(Id, _consoleLimit).ToList();
        QueueConsoleRefresh();
    }

    private async Task SetConsoleLimitAsync(int value)
    {
        _consoleLimit = Math.Clamp(value, 1, MaximumConsoleLines);
        LoadConsole();
        LoadSteamCmdConsole();
        await Task.CompletedTask;
    }

    private async Task SetConsolePausedAsync(bool paused)
    {
        _consolePaused = paused;
        if (!paused && _pendingConsoleLines > 0)
        {
            LoadConsole();
        }

        await Task.CompletedTask;
    }

    private ValueTask<ItemsProviderResult<SteamCmdOutput>> LoadConsoleItems(ItemsProviderRequest request)
    {
        var items = _filteredConsole
            .Skip(request.StartIndex)
            .Take(request.Count)
            .ToArray();
        return ValueTask.FromResult(new ItemsProviderResult<SteamCmdOutput>(items, _filteredConsole.Count));
    }

    private ValueTask<ItemsProviderResult<SteamCmdOutput>> LoadRecentConsoleItems(ItemsProviderRequest request)
    {
        var recent = _console.Count <= 300
            ? _console
            : _console.Skip(_console.Count - 300).ToList();
        var items = recent
            .Skip(request.StartIndex)
            .Take(request.Count)
            .ToArray();
        return ValueTask.FromResult(new ItemsProviderResult<SteamCmdOutput>(items, recent.Count));
    }

    private ValueTask<ItemsProviderResult<SteamCmdOutput>> LoadUpdateConsoleItems(ItemsProviderRequest request)
    {
        var recent = _steamCmdConsole.Count <= 300
            ? _steamCmdConsole
            : _steamCmdConsole.Skip(_steamCmdConsole.Count - 300).ToList();
        var newestFirst = recent
            .AsEnumerable()
            .Reverse()
            .ToList();
        var items = newestFirst
            .Skip(request.StartIndex)
            .Take(request.Count)
            .ToArray();
        return ValueTask.FromResult(new ItemsProviderResult<SteamCmdOutput>(items, newestFirst.Count));
    }

    private void RebuildFilteredConsole()
    {
        _filteredConsole = string.IsNullOrWhiteSpace(_filter)
            ? [.. _console]
            : _console.Where(x => x.Line.Contains(_filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void EnsureConsoleSubscription()
    {
        if (_subscribedConsoleServerId == Id)
        {
            return;
        }

        _consoleSubscription?.Dispose();
        _consoleSubscription = ConsoleBuffer.Subscribe(Id, output =>
        {
            _ = InvokeAsync(() => AddConsoleLine(output));
        });
        _subscribedConsoleServerId = Id;
    }

    private void EnsureSteamCmdConsoleSubscription()
    {
        if (_subscribedSteamCmdConsoleServerId == Id)
        {
            return;
        }

        _steamCmdConsoleSubscription?.Dispose();
        _steamCmdConsoleSubscription = SteamCmdConsoleBuffer.Subscribe(Id, output =>
        {
            _ = InvokeAsync(() => AddSteamCmdConsoleLine(output));
        });
        _subscribedSteamCmdConsoleServerId = Id;
    }

    private void AddConsoleLine(SteamCmdOutput output)
    {
        if (_consolePaused)
        {
            _pendingConsoleLines++;
            StateHasChanged();
            return;
        }

        _console.Add(output);
        TrimConsole();
        if (string.IsNullOrWhiteSpace(_filter) || output.Line.Contains(_filter, StringComparison.OrdinalIgnoreCase))
        {
            _filteredConsole.Add(output);
            while (_filteredConsole.Count > _consoleLimit)
            {
                _filteredConsole.RemoveAt(0);
            }
        }

        QueueConsoleRefresh();
    }

    private void AddSteamCmdConsoleLine(SteamCmdOutput output)
    {
        _steamCmdConsole.Add(output);
        while (_steamCmdConsole.Count > _consoleLimit)
        {
            _steamCmdConsole.RemoveAt(0);
        }

        QueueConsoleRefresh();
    }

    private void TrimConsole()
    {
        while (_console.Count > _consoleLimit)
        {
            _console.RemoveAt(0);
        }
    }

    private void QueueConsoleRefresh()
    {
        if (_consoleRefreshQueued)
        {
            return;
        }

        _consoleRefreshQueued = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(250);
            await InvokeAsync(async () =>
            {
                if (_disposed)
                {
                    return;
                }

                _consoleRefreshQueued = false;
                if (_consoleVirtualize is not null)
                {
                    await _consoleVirtualize.RefreshDataAsync();
                }

                if (_updateConsoleVirtualize is not null)
                {
                    await _updateConsoleVirtualize.RefreshDataAsync();
                }

                StateHasChanged();
            });
        });
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _serverChangedSubscription?.Dispose();
        _consoleSubscription?.Dispose();
        _steamCmdConsoleSubscription?.Dispose();
        await DisposeConfigurationEditorAsync();
        await Task.CompletedTask;
    }

    private async Task LoadLogFilesAsync()
    {
        try
        {
            _logFiles = (await LogService.GetLogFilesAsync(Id, CancellationToken.None)).ToList();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ViewLogFileAsync(string path)
    {
        try
        {
            _selectedLogText = await LogService.ReadLogFileAsync(Id, path, 512 * 1024, CancellationToken.None);
            _selectedLogPath = path;
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }
}
