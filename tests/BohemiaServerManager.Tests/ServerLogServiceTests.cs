using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class ServerLogServiceTests
{
    [Fact]
    public async Task CleanupAsync_deletes_old_supported_logs_inside_approved_roots()
    {
        var root = Path.Combine(Path.GetTempPath(), "bsm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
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
                Name = "Log Test",
                InstallationDirectory = root,
                ProfileDirectory = Path.Combine(root, "profile"),
                ConfigurationDirectory = Path.Combine(root, "config")
            };
            db.ManagedHosts.Add(new ManagedHost { Id = KnownIds.LocalHost, Name = "Local", IsLocal = true });
            db.GameServers.Add(server);
            await db.SaveChangesAsync();

            var logPath = Path.Combine(root, "old.log");
            await File.WriteAllTextAsync(logPath, "old");
            File.SetLastWriteTimeUtc(logPath, DateTime.UtcNow.AddDays(-10));

            var service = new ServerLogService(db);
            var result = await service.CleanupAsync(server.Id, new ServerLogRetentionSettings(1, 16 * 1024 * 1024), CancellationToken.None);

            result.DeletedFiles.Should().Be(1);
            File.Exists(logPath).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
