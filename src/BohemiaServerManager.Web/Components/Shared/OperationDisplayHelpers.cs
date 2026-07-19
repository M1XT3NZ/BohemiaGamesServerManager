using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Services;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Shared;

internal static class OperationDisplayHelpers
{
    private const string InterruptedMessage = "interrupted because the manager stopped";

    public static bool RequiresAttention(TaskExecution operation) =>
        operation.State is TaskExecutionState.Failed or TaskExecutionState.Cancelled
        || WasInterrupted(operation)
        || RequiresSteamGuard(operation);

    public static bool WasInterrupted(TaskExecution operation) =>
        operation.ResultMessage?.Contains(InterruptedMessage, StringComparison.OrdinalIgnoreCase) == true;

    public static bool RequiresSteamGuard(TaskExecution operation) =>
        IsSteamGuardMessage(operation.ResultMessage)
        || operation.Stages.Any(stage => IsSteamGuardMessage(stage.Message) || IsSteamGuardMessage(stage.FailureMessage));

    public static string GetAttentionText(TaskExecution? operation)
    {
        if (operation is null)
        {
            return "";
        }

        if (RequiresSteamGuard(operation))
        {
            return "The latest update needs Steam Guard attention.";
        }

        if (WasInterrupted(operation))
        {
            return "The latest operation was interrupted when the manager stopped.";
        }

        return $"The latest operation needs attention: {operation.ResultMessage}";
    }

    public static string GetStageName(OperationStageKind stage) => stage switch
    {
        OperationStageKind.SteamLogin => "Steam login",
        OperationStageKind.ServerFileUpdate => "Server file update",
        OperationStageKind.WorkshopBatchUpdate => "Workshop batch update",
        OperationStageKind.KeySync => "Key sync",
        OperationStageKind.ConfigValidation => "Config validation",
        OperationStageKind.Restart => "Restart",
        _ => stage.ToString()
    };

    public static Color GetTaskColor(TaskExecutionState state) => state switch
    {
        TaskExecutionState.Succeeded => Color.Success,
        TaskExecutionState.Running or TaskExecutionState.Queued => Color.Info,
        TaskExecutionState.Failed => Color.Error,
        TaskExecutionState.Cancelled => Color.Warning,
        TaskExecutionState.Skipped => Color.Default,
        _ => Color.Default
    };

    public static string FormatDuration(DateTimeOffset? startedAt, DateTimeOffset? finishedAt)
    {
        if (startedAt is null)
        {
            return "-";
        }

        var duration = (finishedAt ?? DateTimeOffset.UtcNow) - startedAt.Value;
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss")
            : duration.ToString(@"m\:ss");
    }

    private static bool IsSteamGuardMessage(string? message) =>
        !string.IsNullOrWhiteSpace(message)
        && SteamCmdOutputClassifier.Classify(message)?.Kind == SteamCmdFailureKind.SteamGuardRequired;
}
