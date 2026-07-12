using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class DashboardServiceTests
{
    [Fact]
    public async Task GetSnapshotAsync_orders_date_time_offset_values_in_memory_for_sqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var server = new GameServer
        {
            ManagedHostId = KnownIds.LocalHost,
            GameDefinitionId = KnownIds.Arma3Definition,
            Name = "SQLite test server",
            InstallationDirectory = Path.GetFullPath("server"),
            SteamCmdDirectory = Path.GetFullPath("steamcmd"),
            ProfileDirectory = Path.GetFullPath("profile"),
            ConfigurationDirectory = Path.GetFullPath("config"),
            WorkingDirectory = Path.GetFullPath("server"),
            Port = 2302,
            QueryPort = 2303,
            RconPort = 2304,
            RuntimeState = ServerRuntimeState.Running
        };

        db.ManagedHosts.Add(new ManagedHost
        {
            Id = KnownIds.LocalHost,
            Name = "Local",
            MachineName = "test",
            OperatingSystem = "test",
            Architecture = "x64",
            IsLocal = true
        });
        db.GameServers.Add(server);
        db.ServerMetrics.AddRange(
            new ServerMetric { GameServerId = server.Id, ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-5), CpuPercent = 10 },
            new ServerMetric { GameServerId = server.Id, ObservedAt = DateTimeOffset.UtcNow, CpuPercent = 25 });
        var oldEvent = new ServerEvent { Message = "old" };
        var newEvent = new ServerEvent { Message = "new" };
        db.ServerEvents.AddRange(oldEvent, newEvent);
        await db.SaveChangesAsync();

        oldEvent.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        newEvent.CreatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var snapshot = await new DashboardService(db).GetSnapshotAsync(CancellationToken.None);

        snapshot.Servers.Single().CpuPercent.Should().Be(25);
        snapshot.RecentEvents.First().Should().Be("new");
    }

    [Fact]
    public async Task GetSnapshotAsync_only_reports_uptime_for_running_servers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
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
            CreateServer("Running", ServerRuntimeState.Running, DateTimeOffset.UtcNow.AddMinutes(-15)),
            CreateServer("Stopped", ServerRuntimeState.Stopped, DateTimeOffset.UtcNow.AddHours(-3)));
        await db.SaveChangesAsync();

        var snapshot = await new DashboardService(db).GetSnapshotAsync(CancellationToken.None);

        snapshot.Servers.Single(x => x.Name == "Running").Uptime.Should().NotBeNull();
        snapshot.Servers.Single(x => x.Name == "Stopped").Uptime.Should().BeNull();
    }

    private static GameServer CreateServer(string name, ServerRuntimeState state, DateTimeOffset? startedAt) =>
        new()
        {
            ManagedHostId = KnownIds.LocalHost,
            GameDefinitionId = KnownIds.Arma3Definition,
            Name = name,
            InstallationDirectory = Path.GetFullPath(Path.Combine("server", name)),
            SteamCmdDirectory = Path.GetFullPath("steamcmd"),
            ProfileDirectory = Path.GetFullPath("profile"),
            ConfigurationDirectory = Path.GetFullPath("config"),
            WorkingDirectory = Path.GetFullPath(Path.Combine("server", name)),
            Port = name == "Running" ? 2302 : 2402,
            QueryPort = name == "Running" ? 2303 : 2403,
            RconPort = name == "Running" ? 2304 : 2404,
            RuntimeState = state,
            StartedAt = startedAt
        };
}
