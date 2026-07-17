using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class ApplicationSettingsServiceTests
{
    [Fact]
    public async Task GetServerRootAsync_uses_platform_default()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ApplicationSettingsService(db);

        var root = await service.GetServerRootAsync(CancellationToken.None);

        root.Should().Be(Path.GetFullPath(ApplicationSettingsService.GetDefaultServerRoot()));
        if (OperatingSystem.IsWindows())
        {
            root.Should().Be(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "servers"));
        }
    }

    [Fact]
    public async Task System_profile_defaults_are_replaced_with_machine_data_defaults()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        db.ApplicationSettings.AddRange(
            new()
            {
                Key = "paths:server-root",
                Value = @"C:\WINDOWS\system32\config\systemprofile\AppData\Local\BohemiaServerManager"
            },
            new()
            {
                Key = "paths:steamcmd-directory",
                Value = @"C:\WINDOWS\system32\config\systemprofile\AppData\Local\BohemiaServerManager\steamcmd"
            });
        await db.SaveChangesAsync();
        var service = new ApplicationSettingsService(db);

        var root = await service.GetServerRootAsync(CancellationToken.None);
        var steamCmd = await service.GetSteamCmdDirectoryAsync(CancellationToken.None);

        root.Should().Be(Path.GetFullPath(ApplicationSettingsService.GetDefaultServerRoot()));
        steamCmd.Should().Be(Path.GetFullPath(ApplicationSettingsService.GetDefaultSteamCmdDirectory()));
    }

    [Fact]
    public async Task SetServerRootAsync_persists_absolute_path_and_creates_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), "bsm-settings-tests", Guid.NewGuid().ToString("N"));
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var service = new ApplicationSettingsService(db);

            await service.SetServerRootAsync(root, CancellationToken.None);

            Directory.Exists(root).Should().BeTrue();
            (await service.GetServerRootAsync(CancellationToken.None)).Should().Be(Path.GetFullPath(root));
            db.ApplicationSettings.Single(x => x.Key == "paths:server-root").Value.Should().Be(Path.GetFullPath(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SteamCmdDirectory_defaults_under_server_root_and_can_be_changed()
    {
        var root = Path.Combine(Path.GetTempPath(), "bsm-settings-tests", Guid.NewGuid().ToString("N"));
        var steamCmd = Path.Combine(Path.GetTempPath(), "bsm-settings-tests", Guid.NewGuid().ToString("N"), "steamcmd");
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var service = new ApplicationSettingsService(db);

            await service.SetServerRootAsync(root, CancellationToken.None);
            var expectedDefault = OperatingSystem.IsWindows()
                ? ApplicationSettingsService.GetDefaultSteamCmdDirectory()
                : Path.Combine(Path.GetFullPath(root), "steamcmd");
            (await service.GetSteamCmdDirectoryAsync(CancellationToken.None)).Should().Be(expectedDefault);

            await service.SetSteamCmdDirectoryAsync(steamCmd, CancellationToken.None);

            Directory.Exists(steamCmd).Should().BeTrue();
            (await service.GetSteamCmdDirectoryAsync(CancellationToken.None)).Should().Be(Path.GetFullPath(steamCmd));
            db.ApplicationSettings.Single(x => x.Key == "paths:steamcmd-directory").Value.Should().Be(Path.GetFullPath(steamCmd));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            var steamRoot = Path.GetDirectoryName(steamCmd);
            if (!string.IsNullOrWhiteSpace(steamRoot) && Directory.Exists(steamRoot))
            {
                Directory.Delete(steamRoot, recursive: true);
            }
        }
    }

    private static async Task<ApplicationDbContext> CreateDbAsync(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }
}
