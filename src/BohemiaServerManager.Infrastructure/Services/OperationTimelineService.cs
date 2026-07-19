using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class OperationTimelineService(ApplicationDbContext dbContext, IRealtimeNotifier realtimeNotifier)
{
    private const int MaximumPersistedLogEntries = 500;

    public static readonly OperationStageKind[] StandardUpdateStages =
    [
        OperationStageKind.SteamLogin,
        OperationStageKind.ServerFileUpdate,
        OperationStageKind.WorkshopBatchUpdate,
        OperationStageKind.KeySync,
        OperationStageKind.ConfigValidation,
        OperationStageKind.Restart
    ];

    public async Task<TaskExecution> CreateAsync(
        Guid serverId,
        ScheduledActionKind actionKind,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = new TaskExecution
        {
            GameServerId = serverId,
            ActionKind = actionKind,
            State = TaskExecutionState.Queued,
            StartedAt = DateTimeOffset.UtcNow,
            ResultMessage = message
        };

        var sortOrder = 0;
        foreach (var stage in StandardUpdateStages)
        {
            execution.Stages.Add(new TaskExecutionStage
            {
                StageKind = stage,
                SortOrder = sortOrder += 10,
                State = TaskExecutionState.Queued,
                Message = "Waiting."
            });
        }

        dbContext.TaskExecutions.Add(execution);
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
        return execution;
    }

    public async Task StartStageAsync(
        Guid executionId,
        OperationStageKind stageKind,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = await LoadExecutionAsync(executionId, cancellationToken);
        var stage = FindStage(execution, stageKind);
        var now = DateTimeOffset.UtcNow;
        execution.State = TaskExecutionState.Running;
        execution.ResultMessage = message;
        stage.State = TaskExecutionState.Running;
        stage.StartedAt ??= now;
        stage.FinishedAt = null;
        stage.Message = message;
        stage.FailureMessage = "";
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
    }

    public async Task CompleteStageAsync(
        Guid executionId,
        OperationStageKind stageKind,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = await LoadExecutionAsync(executionId, cancellationToken);
        var stage = FindStage(execution, stageKind);
        stage.State = TaskExecutionState.Succeeded;
        stage.FinishedAt = DateTimeOffset.UtcNow;
        stage.Message = message;
        stage.FailureMessage = "";
        execution.ResultMessage = message;
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
    }

    public async Task FailStageAsync(
        Guid executionId,
        OperationStageKind stageKind,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = await LoadExecutionAsync(executionId, cancellationToken);
        var stage = FindStage(execution, stageKind);
        stage.State = TaskExecutionState.Failed;
        stage.StartedAt ??= DateTimeOffset.UtcNow;
        stage.FinishedAt = DateTimeOffset.UtcNow;
        stage.Message = message;
        stage.FailureMessage = message;
        execution.ResultMessage = message;
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
    }

    public async Task SkipStageAsync(
        Guid executionId,
        OperationStageKind stageKind,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = await LoadExecutionAsync(executionId, cancellationToken);
        var stage = FindStage(execution, stageKind);
        stage.State = TaskExecutionState.Skipped;
        stage.FinishedAt = DateTimeOffset.UtcNow;
        stage.Message = message;
        stage.FailureMessage = "";
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
    }

    public async Task FailRunningStageAsync(
        Guid executionId,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = await LoadExecutionAsync(executionId, cancellationToken);
        var stage = execution.Stages
            .OrderBy(x => x.SortOrder)
            .LastOrDefault(x => x.State == TaskExecutionState.Running);
        if (stage is null)
        {
            return;
        }

        stage.State = TaskExecutionState.Failed;
        stage.FinishedAt = DateTimeOffset.UtcNow;
        stage.Message = message;
        stage.FailureMessage = message;
        execution.ResultMessage = message;
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
    }

    public async Task FinishAsync(
        Guid executionId,
        TaskExecutionState state,
        string message,
        CancellationToken cancellationToken)
    {
        var execution = await LoadExecutionAsync(executionId, cancellationToken);
        execution.State = state;
        execution.FinishedAt = DateTimeOffset.UtcNow;
        execution.ResultMessage = message;

        foreach (var stage in execution.Stages.Where(x => x.State == TaskExecutionState.Queued))
        {
            stage.State = TaskExecutionState.Skipped;
            stage.FinishedAt = DateTimeOffset.UtcNow;
            stage.Message = "Not needed for this operation.";
        }

        foreach (var stage in execution.Stages.Where(x => x.State == TaskExecutionState.Running))
        {
            stage.State = state;
            stage.FinishedAt = DateTimeOffset.UtcNow;
            stage.Message = message;
            if (state == TaskExecutionState.Failed)
            {
                stage.FailureMessage = message;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(execution, cancellationToken);
    }

    public async Task AppendOutputAsync(
        Guid executionId,
        string line,
        bool isError,
        SteamCmdProgress? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        var nextSequence = ((await dbContext.TaskExecutionLogEntries
            .Where(x => x.TaskExecutionId == executionId)
            .MaxAsync(x => (int?)x.Sequence, cancellationToken)) ?? 0) + 1;

        dbContext.TaskExecutionLogEntries.Add(new TaskExecutionLogEntry
        {
            TaskExecutionId = executionId,
            Timestamp = DateTimeOffset.UtcNow,
            Sequence = nextSequence,
            IsError = isError,
            Line = line,
            ProgressState = progress?.State ?? "",
            ProgressPercent = progress?.Percent
        });

        var oldIds = await dbContext.TaskExecutionLogEntries
            .Where(x => x.TaskExecutionId == executionId && x.Sequence <= nextSequence - MaximumPersistedLogEntries)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        if (oldIds.Count > 0)
        {
            await dbContext.TaskExecutionLogEntries
                .Where(x => oldIds.Contains(x.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.DashboardChangedAsync(cancellationToken);
    }

    private async Task<TaskExecution> LoadExecutionAsync(Guid executionId, CancellationToken cancellationToken) =>
        await dbContext.TaskExecutions
            .Include(x => x.Stages)
            .FirstOrDefaultAsync(x => x.Id == executionId, cancellationToken)
        ?? throw new InvalidOperationException("Operation was not found.");

    private static TaskExecutionStage FindStage(TaskExecution execution, OperationStageKind stageKind) =>
        execution.Stages.FirstOrDefault(x => x.StageKind == stageKind)
        ?? throw new InvalidOperationException($"Operation stage {stageKind} was not found.");

    private async Task NotifyChangedAsync(TaskExecution execution, CancellationToken cancellationToken)
    {
        if (execution.GameServerId is { } serverId)
        {
            await realtimeNotifier.ServerChangedAsync(serverId, cancellationToken);
        }

        await realtimeNotifier.DashboardChangedAsync(cancellationToken);
    }
}
