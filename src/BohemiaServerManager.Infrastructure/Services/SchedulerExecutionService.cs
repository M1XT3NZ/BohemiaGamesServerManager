using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SchedulerExecutionService(
    ApplicationDbContext dbContext,
    IScheduledActionRunner actionRunner,
    ILogger<SchedulerExecutionService> logger,
    NotificationService? notificationService = null)
{
    private const int MaximumDueTasksPerPoll = 10;

    public async Task<int> ExecuteDueAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await EnsureNextRunTimesAsync(nowUtc, cancellationToken);

        var candidates = await dbContext.ScheduledTasks
            .Include(x => x.GameServer)
            .Where(x => x.IsEnabled && x.NextRunAt != null)
            .ToListAsync(cancellationToken);

        var dueTasks = candidates
            .Where(x => x.NextRunAt <= nowUtc)
            .OrderBy(x => x.NextRunAt)
            .Take(MaximumDueTasksPerPoll)
            .ToList();

        var executed = 0;
        foreach (var task in dueTasks)
        {
            if (await HasRunningExecutionAsync(task.Id, cancellationToken))
            {
                continue;
            }

            await ExecuteTaskAsync(task, nowUtc, cancellationToken);
            executed++;
        }

        return executed;
    }

    private async Task EnsureNextRunTimesAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var tasks = await dbContext.ScheduledTasks
            .Where(x => x.IsEnabled && x.NextRunAt == null)
            .ToListAsync(cancellationToken);

        foreach (var task in tasks)
        {
            try
            {
                task.NextRunAt = GetNextRunAt(task, nowUtc);
            }
            catch (Exception ex)
            {
                task.IsEnabled = false;
                task.LastResult = $"Disabled because the schedule is invalid: {ex.Message}";
                logger.LogWarning(ex, "Disabled invalid scheduled task {TaskId}.", task.Id);
            }
        }

        if (tasks.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task ExecuteTaskAsync(ScheduledTask task, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var scheduledFor = task.NextRunAt ?? nowUtc;
        task.NextRunAt = GetNextRunAt(task, nowUtc);

        var execution = new TaskExecution
        {
            ScheduledTaskId = task.Id,
            GameServerId = task.GameServerId,
            ActionKind = task.ActionKind,
            State = TaskExecutionState.Running,
            StartedAt = nowUtc,
            ResultMessage = $"Scheduled task '{task.Name}' started. Scheduled for {scheduledFor:u}."
        };

        dbContext.TaskExecutions.Add(execution);
        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            var message = await actionRunner.RunAsync(task, cancellationToken);
            execution.State = TaskExecutionState.Succeeded;
            execution.FinishedAt = DateTimeOffset.UtcNow;
            execution.ResultMessage = message;
            task.LastRunAt = execution.FinishedAt;
            task.LastResult = message;
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = task.GameServerId,
                EventType = "ScheduledTaskSucceeded",
                Severity = "Information",
                Message = $"Scheduled task '{task.Name}' succeeded: {message}"
            });
        }
        catch (Exception ex)
        {
            execution.State = TaskExecutionState.Failed;
            execution.FinishedAt = DateTimeOffset.UtcNow;
            execution.ResultMessage = ex.Message;
            task.LastRunAt = execution.FinishedAt;
            task.LastResult = $"Failed: {ex.Message}";
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = task.GameServerId,
                EventType = "ScheduledTaskFailed",
                Severity = "Error",
                Message = $"Scheduled task '{task.Name}' failed: {ex.Message}"
            });
            logger.LogError(ex, "Scheduled task {TaskId} failed.", task.Id);
            if (notificationService is not null)
            {
                await notificationService.NotifyServerEventAsync(
                    task.GameServer?.Name,
                    "ScheduledTaskFailed",
                    "Error",
                    $"Scheduled task '{task.Name}' failed: {ex.Message}",
                    CancellationToken.None);
            }
        }

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<bool> HasRunningExecutionAsync(Guid taskId, CancellationToken cancellationToken) =>
        await dbContext.TaskExecutions.AnyAsync(
            x => x.ScheduledTaskId == taskId
                && (x.State == TaskExecutionState.Queued || x.State == TaskExecutionState.Running),
            cancellationToken);

    private static DateTimeOffset GetNextRunAt(ScheduledTask task, DateTimeOffset afterUtc) =>
        CronSchedule
            .Parse(task.CronExpression)
            .GetNextOccurrence(afterUtc, TimeZoneInfo.FindSystemTimeZoneById(task.TimeZoneId));
}
