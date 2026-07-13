using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class ServerMetricHistoryServiceTests
{
    [Fact]
    public async Task GetHistoryAsync_filters_date_time_offset_values_in_memory_for_sqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var serverId = Guid.NewGuid();
        db.ServerMetrics.AddRange(
            new ServerMetric { GameServerId = serverId, ObservedAt = DateTimeOffset.UtcNow.AddHours(-2), CpuPercent = 10 },
            new ServerMetric { GameServerId = serverId, ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-5), CpuPercent = 20 },
            new ServerMetric { GameServerId = Guid.NewGuid(), ObservedAt = DateTimeOffset.UtcNow, CpuPercent = 90 });
        await db.SaveChangesAsync();

        var rows = await new ServerMetricHistoryService(db).GetHistoryAsync(serverId, TimeSpan.FromHours(1), CancellationToken.None);

        rows.Should().ContainSingle();
        rows.Single().CpuPercent.Should().Be(20);
    }
}
