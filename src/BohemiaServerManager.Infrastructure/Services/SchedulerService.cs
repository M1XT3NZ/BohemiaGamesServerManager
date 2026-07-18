using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SchedulerService(ApplicationDbContext dbContext)
{
    public async Task<IReadOnlyList<ScheduledTask>> ListAsync(CancellationToken cancellationToken) =>
        await dbContext.ScheduledTasks
            .Include(x => x.GameServer)
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

    public async Task<Guid> CreateAsync(ScheduledTaskEditModel model, CancellationToken cancellationToken)
    {
        var schedule = await ValidateAsync(model, cancellationToken);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(model.TimeZoneId);
        var task = new ScheduledTask
        {
            GameServerId = model.GameServerId,
            Name = model.Name.Trim(),
            ActionKind = model.ActionKind,
            CronExpression = model.CronExpression.Trim(),
            TimeZoneId = model.TimeZoneId.Trim(),
            IsEnabled = model.IsEnabled,
            NextRunAt = schedule.GetNextOccurrence(DateTimeOffset.UtcNow, timeZone)
        };

        dbContext.ScheduledTasks.Add(task);
        await dbContext.SaveChangesAsync(cancellationToken);
        return task.Id;
    }

    public async Task SetEnabledAsync(Guid taskId, bool enabled, CancellationToken cancellationToken)
    {
        var task = await dbContext.ScheduledTasks.FirstOrDefaultAsync(x => x.Id == taskId, cancellationToken)
            ?? throw new InvalidOperationException("Scheduled task was not found.");
        task.IsEnabled = enabled;
        if (enabled && task.NextRunAt is null)
        {
            task.NextRunAt = CronSchedule
                .Parse(task.CronExpression)
                .GetNextOccurrence(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(task.TimeZoneId));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid taskId, CancellationToken cancellationToken)
    {
        var task = await dbContext.ScheduledTasks.FirstOrDefaultAsync(x => x.Id == taskId, cancellationToken)
            ?? throw new InvalidOperationException("Scheduled task was not found.");
        dbContext.ScheduledTasks.Remove(task);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<CronSchedule> ValidateAsync(ScheduledTaskEditModel model, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
        {
            throw new InvalidOperationException("Schedule name is required.");
        }

        if (string.IsNullOrWhiteSpace(model.CronExpression))
        {
            throw new InvalidOperationException("Cron expression is required.");
        }

        _ = TimeZoneInfo.FindSystemTimeZoneById(model.TimeZoneId);
        var schedule = CronSchedule.Parse(model.CronExpression);
        if (model.GameServerId is not null
            && !await dbContext.GameServers.AnyAsync(x => x.Id == model.GameServerId, cancellationToken))
        {
            throw new InvalidOperationException("Selected server was not found.");
        }

        return schedule;
    }
}
