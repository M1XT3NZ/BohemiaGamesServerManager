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
        var otherServerId = Guid.NewGuid();
        db.ManagedHosts.Add(new ManagedHost
        {
            Id = KnownIds.LocalHost,
            Name = "Local",
            MachineName = "test",
            OperatingSystem = "test",
            Architecture = "x64",
            IsLocal = true
        });
        db.GameServers.AddRange(
            CreateServer(serverId, "Primary", 2302),
            CreateServer(otherServerId, "Other", 2402));
        db.ServerMetrics.AddRange(
            new ServerMetric { GameServerId = serverId, ObservedAt = DateTimeOffset.UtcNow.AddHours(-2), CpuPercent = 10 },
            new ServerMetric { GameServerId = serverId, ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-5), CpuPercent = 20 },
            new ServerMetric { GameServerId = otherServerId, ObservedAt = DateTimeOffset.UtcNow, CpuPercent = 90 });
        await db.SaveChangesAsync();

        var rows = await new ServerMetricHistoryService(db).GetHistoryAsync(serverId, TimeSpan.FromHours(1), CancellationToken.None);

        rows.Should().ContainSingle();
        rows.Single().CpuPercent.Should().Be(20);
    }

    private static GameServer CreateServer(Guid id, string name, int port) =>
        new()
        {
            Id = id,
            ManagedHostId = KnownIds.LocalHost,
            GameDefinitionId = KnownIds.Arma3Definition,
            Name = name,
            InstallationDirectory = Path.GetFullPath(Path.Combine("server", name)),
            SteamCmdDirectory = Path.GetFullPath("steamcmd"),
            ProfileDirectory = Path.GetFullPath("profile"),
            ConfigurationDirectory = Path.GetFullPath("config"),
            WorkingDirectory = Path.GetFullPath(Path.Combine("server", name)),
            Port = port,
            QueryPort = port + 1,
            RconPort = port + 2
        };
}
