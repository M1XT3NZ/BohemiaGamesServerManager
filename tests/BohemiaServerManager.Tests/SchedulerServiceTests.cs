using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BohemiaServerManager.Tests;

public sealed class SchedulerServiceTests
{
    [Fact]
    public async Task Create_toggle_and_delete_schedule()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var service = new SchedulerService(db);

        var id = await service.CreateAsync(new ScheduledTaskEditModel
        {
            Name = "Daily restart",
            ActionKind = ScheduledActionKind.Restart,
            CronExpression = "0 4 * * *",
            TimeZoneId = TimeZoneInfo.Utc.Id,
            IsEnabled = true
        }, CancellationToken.None);

        var task = (await service.ListAsync(CancellationToken.None)).Single();
        task.Id.Should().Be(id);
        task.IsEnabled.Should().BeTrue();
        task.NextRunAt.Should().NotBeNull();

        await service.SetEnabledAsync(id, false, CancellationToken.None);
        (await service.ListAsync(CancellationToken.None)).Single().IsEnabled.Should().BeFalse();

        await service.DeleteAsync(id, CancellationToken.None);
        (await service.ListAsync(CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task ExecutionService_runs_due_schedule_and_updates_state()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var now = DateTimeOffset.Parse("2026-07-18T12:00:00Z");
        var task = new ScheduledTask
        {
            Name = "Due restart",
            ActionKind = ScheduledActionKind.Restart,
            CronExpression = "0 * * * *",
            TimeZoneId = TimeZoneInfo.Utc.Id,
            IsEnabled = true,
            NextRunAt = now.AddMinutes(-5)
        };
        db.ScheduledTasks.Add(task);
        await db.SaveChangesAsync();
        var runner = new RecordingScheduledActionRunner("restart complete");
        var service = new SchedulerExecutionService(db, runner, NullLogger<SchedulerExecutionService>.Instance);

        var executed = await service.ExecuteDueAsync(now, CancellationToken.None);

        executed.Should().Be(1);
        runner.Actions.Should().ContainSingle(x => x == ScheduledActionKind.Restart);
        var reloaded = await db.ScheduledTasks.SingleAsync();
        reloaded.LastRunAt.Should().NotBeNull();
        reloaded.LastResult.Should().Be("restart complete");
        reloaded.NextRunAt.Should().BeAfter(now);
        var execution = await db.TaskExecutions.SingleAsync();
        execution.ScheduledTaskId.Should().Be(task.Id);
        execution.State.Should().Be(TaskExecutionState.Succeeded);
        (await db.ServerEvents.SingleAsync()).EventType.Should().Be("ScheduledTaskSucceeded");
    }

    [Fact]
    public async Task ExecutionService_does_not_duplicate_running_schedule()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var now = DateTimeOffset.Parse("2026-07-18T12:00:00Z");
        var task = new ScheduledTask
        {
            Name = "Due restart",
            ActionKind = ScheduledActionKind.Restart,
            CronExpression = "0 * * * *",
            TimeZoneId = TimeZoneInfo.Utc.Id,
            IsEnabled = true,
            NextRunAt = now.AddMinutes(-5)
        };
        db.ScheduledTasks.Add(task);
        db.TaskExecutions.Add(new TaskExecution
        {
            ScheduledTask = task,
            ActionKind = ScheduledActionKind.Restart,
            State = TaskExecutionState.Running,
            StartedAt = now.AddMinutes(-1)
        });
        await db.SaveChangesAsync();
        var runner = new RecordingScheduledActionRunner("restart complete");
        var service = new SchedulerExecutionService(db, runner, NullLogger<SchedulerExecutionService>.Instance);

        var executed = await service.ExecuteDueAsync(now, CancellationToken.None);

        executed.Should().Be(0);
        runner.Actions.Should().BeEmpty();
        (await db.TaskExecutions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ExecutionService_records_failed_schedule()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var now = DateTimeOffset.Parse("2026-07-18T12:00:00Z");
        var task = new ScheduledTask
        {
            Name = "Due backup",
            ActionKind = ScheduledActionKind.CreateBackup,
            CronExpression = "0 * * * *",
            TimeZoneId = TimeZoneInfo.Utc.Id,
            IsEnabled = true,
            NextRunAt = now.AddMinutes(-5)
        };
        db.ScheduledTasks.Add(task);
        await db.SaveChangesAsync();
        var runner = new RecordingScheduledActionRunner("unused", new InvalidOperationException("backup worker missing"));
        var service = new SchedulerExecutionService(db, runner, NullLogger<SchedulerExecutionService>.Instance);

        var executed = await service.ExecuteDueAsync(now, CancellationToken.None);

        executed.Should().Be(1);
        var reloaded = await db.ScheduledTasks.SingleAsync();
        reloaded.LastResult.Should().Be("Failed: backup worker missing");
        var execution = await db.TaskExecutions.SingleAsync();
        execution.State.Should().Be(TaskExecutionState.Failed);
        (await db.ServerEvents.SingleAsync()).EventType.Should().Be("ScheduledTaskFailed");
    }

    private sealed class RecordingScheduledActionRunner(
        string result,
        Exception? exception = null) : IScheduledActionRunner
    {
        public List<ScheduledActionKind> Actions { get; } = [];

        public Task<string> RunAsync(ScheduledTask task, CancellationToken cancellationToken)
        {
            Actions.Add(task.ActionKind);
            return exception is null
                ? Task.FromResult(result)
                : Task.FromException<string>(exception);
        }
    }
}
