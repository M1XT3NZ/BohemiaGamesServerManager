using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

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

        await service.SetEnabledAsync(id, false, CancellationToken.None);
        (await service.ListAsync(CancellationToken.None)).Single().IsEnabled.Should().BeFalse();

        await service.DeleteAsync(id, CancellationToken.None);
        (await service.ListAsync(CancellationToken.None)).Should().BeEmpty();
    }
}
