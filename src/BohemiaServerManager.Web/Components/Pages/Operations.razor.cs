using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using BohemiaServerManager.Web.Components.Shared;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using MudBlazor;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text;

namespace BohemiaServerManager.Web.Components.Pages;

public partial class Operations
{
    private List<TaskExecution> _operations = [];
    private readonly Dictionary<Guid, string?> _steamGuardCodes = [];
    private IDisposable? _dashboardSubscription;
    private bool _refreshQueued;
    private bool _disposed;
    private string _serverFilter = "";
    private TaskExecutionState? _stateFilter;
    private ScheduledActionKind? _actionFilter;
    private bool _attentionOnly;

    private List<TaskExecution> FilteredOperations => _operations
        .Where(operation => string.IsNullOrWhiteSpace(_serverFilter)
            || (operation.GameServer?.Name ?? "Server deleted").Contains(_serverFilter, StringComparison.OrdinalIgnoreCase))
        .Where(operation => _stateFilter is null || operation.State == _stateFilter)
        .Where(operation => _actionFilter is null || operation.ActionKind == _actionFilter)
        .Where(operation => !_attentionOnly || OperationDisplayHelpers.RequiresAttention(operation))
        .ToList();

    protected override async Task OnInitializedAsync()
    {
        _dashboardSubscription = RealtimeNotifier.SubscribeDashboardChanged(QueueRefresh);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var rows = await DbContext.TaskExecutions
            .Include(x => x.GameServer)
            .Include(x => x.Stages)
            .Include(x => x.Logs)
            .Where(x => x.ActionKind == ScheduledActionKind.UpdateServer || x.ActionKind == ScheduledActionKind.UpdateMods)
            .ToListAsync();

        _operations = rows
            .OrderByDescending(GetOperationSortTime)
            .Take(30)
            .ToList();
    }

    private void QueueRefresh()
    {
        if (_refreshQueued || _disposed)
        {
            return;
        }

        _refreshQueued = true;
        _ = InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(250);
                if (_disposed)
                {
                    return;
                }

                await LoadAsync();
                StateHasChanged();
            }
            finally
            {
                _refreshQueued = false;
            }
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _dashboardSubscription?.Dispose();
    }

    private async Task RetryAsync(TaskExecution operation)
    {
        if (operation.GameServerId is not { } serverId)
        {
            return;
        }

        try
        {
            if (operation.ActionKind == ScheduledActionKind.UpdateMods)
            {
                await ModService.StartUpdateEnabledModsAsync(serverId, null, CancellationToken.None);
                Snackbar.Add("Workshop mod update started.", Severity.Info);
            }
            else if (operation.ActionKind == ScheduledActionKind.UpdateServer)
            {
                await Commands.UpdateAsync(serverId, null, CancellationToken.None);
                Snackbar.Add("Server update completed.", Severity.Success);
            }

            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task SaveSteamGuardAndRetryAsync(TaskExecution operation)
    {
        var code = GetSteamGuardCode(operation.Id);
        if (string.IsNullOrWhiteSpace(code))
        {
            Snackbar.Add("Enter the Steam Guard code first.", Severity.Warning);
            return;
        }

        try
        {
            await SteamCredentialStore.SetSteamGuardCodeAsync(code, CancellationToken.None);
            Snackbar.Add("Steam Guard code saved for the next SteamCMD operation.", Severity.Info);
            await RetryAsync(operation);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ClearAsync(TaskExecution operation)
    {
        if (operation.State is TaskExecutionState.Running or TaskExecutionState.Queued)
        {
            Snackbar.Add("Running operations cannot be cleared.", Severity.Warning);
            return;
        }

        DbContext.TaskExecutions.Remove(operation);
        await DbContext.SaveChangesAsync();
        _steamGuardCodes.Remove(operation.Id);
        await LoadAsync();
        Snackbar.Add("Operation cleared.", Severity.Success);
    }

    private async Task ClearSucceededAsync()
    {
        var operations = _operations
            .Where(x => x.State == TaskExecutionState.Succeeded)
            .ToArray();
        if (operations.Length == 0)
        {
            Snackbar.Add("No succeeded operations to clear.", Severity.Info);
            return;
        }

        if (!await ConfirmClearAsync(operations.Length, "succeeded"))
        {
            return;
        }

        DbContext.TaskExecutions.RemoveRange(operations);
        await DbContext.SaveChangesAsync();
        await LoadAsync();
        Snackbar.Add($"Cleared {DisplayNames.Count(operations.Length, "succeeded operation")}.", Severity.Success);
    }

    private async Task ClearFilteredCompletedAsync()
    {
        var operations = FilteredOperations
            .Where(x => x.State is not (TaskExecutionState.Running or TaskExecutionState.Queued))
            .ToArray();
        if (operations.Length == 0)
        {
            Snackbar.Add("No completed filtered operations to clear.", Severity.Info);
            return;
        }

        if (!await ConfirmClearAsync(operations.Length, "completed"))
        {
            return;
        }

        DbContext.TaskExecutions.RemoveRange(operations);
        await DbContext.SaveChangesAsync();
        await LoadAsync();
        Snackbar.Add($"Cleared {DisplayNames.Count(operations.Length, "operation")}.", Severity.Success);
    }

    private async Task<bool> ConfirmClearAsync(int count, string kind)
    {
        var noun = count == 1 ? "operation" : "operations";
        var confirmed = await DialogService.ShowMessageBoxAsync(
            $"Clear {count} {kind} {noun}?",
            "Their stage timelines and persisted output are deleted. This can't be undone.",
            yesText: $"Clear {count} {noun}",
            cancelText: "Cancel");
        return confirmed == true;
    }

    private async Task DownloadOutputAsync(TaskExecution operation)
    {
        var lines = operation.Logs
            .OrderBy(x => x.Sequence)
            .Select(x => $"{x.Timestamp:O} {(x.IsError ? "ERR" : "OUT")} {x.Line}");
        var content = string.Join(Environment.NewLine, lines);
        var fileName = $"operation-{operation.Id:N}.log";
        await JS.InvokeVoidAsync("BlazorDownloadText", fileName, "text/plain", content);
    }

    private async Task CancelAsync(TaskExecution operation)
    {
        if (operation.GameServerId is not { } serverId)
        {
            return;
        }

        try
        {
            var cancelled = await Commands.CancelUpdateAsync(serverId, null, CancellationToken.None);
            Snackbar.Add(cancelled ? "Cancellation requested." : "No running operation was found.", cancelled ? Severity.Warning : Severity.Info);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private static bool CanRetry(TaskExecution operation) =>
        operation.GameServerId is not null
        && operation.ActionKind is ScheduledActionKind.UpdateServer or ScheduledActionKind.UpdateMods
        && operation.State is TaskExecutionState.Failed or TaskExecutionState.Cancelled;

    private string? GetSteamGuardCode(Guid operationId) =>
        _steamGuardCodes.TryGetValue(operationId, out var code) ? code : null;

    private void SetSteamGuardCode(Guid operationId, string? code) =>
        _steamGuardCodes[operationId] = code;

    private static int GetRetryCount(TaskExecution operation) =>
        operation.Logs.Count(x => x.Line.Contains("Retrying attempt", StringComparison.OrdinalIgnoreCase));

    private static TaskExecutionLogEntry? GetLatestProgress(TaskExecution operation) =>
        operation.Logs
            .Where(x => !string.IsNullOrWhiteSpace(x.ProgressState))
            .OrderByDescending(x => x.Sequence)
            .FirstOrDefault();

    private static string FormatProgress(TaskExecutionLogEntry? progress)
    {
        if (progress is null)
        {
            return "-";
        }

        return progress.ProgressPercent is null
            ? progress.ProgressState
            : $"{progress.ProgressState} {progress.ProgressPercent}%";
    }

    private static Color GetProgressColor(TaskExecutionLogEntry? progress) =>
        progress?.ProgressState switch
        {
            "Completed" => Color.Success,
            "Failed" => Color.Error,
            "Downloading" or "Validating" or "Checking updates" or "Working" => Color.Info,
            _ => Color.Default
        };

    private static DateTimeOffset GetOperationSortTime(TaskExecution operation) =>
        operation.FinishedAt ?? operation.StartedAt;

    private static TaskExecutionStage? GetCurrentStage(TaskExecution operation) =>
        operation.Stages
            .OrderBy(x => x.SortOrder)
            .FirstOrDefault(x => x.State == TaskExecutionState.Running)
        ?? operation.Stages
            .OrderByDescending(x => x.FinishedAt ?? x.StartedAt ?? x.CreatedAt)
            .FirstOrDefault(x => x.State != TaskExecutionState.Skipped);

    private static string? GetFailure(TaskExecution operation) =>
        operation.Stages
            .OrderBy(x => x.SortOrder)
            .Select(x => x.FailureMessage)
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
}
