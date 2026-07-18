using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class ApplicationDbContextTests
{
    [Fact]
    public async Task EnsureCreated_seeds_supported_game_definitions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var definitions = await db.GameDefinitions.OrderBy(x => x.Name).ToListAsync();

        definitions.Should().HaveCount(4);
        definitions.Should().Contain(x => x.Kind == GameKind.Arma3 && x.SteamServerAppId == 233780);
        definitions.Should().Contain(x => x.Kind == GameKind.ArmaReforger && x.SteamServerAppId == 1874900);
        definitions.Should().Contain(x => x.Kind == GameKind.DayZ && x.SteamServerAppId == 223350);
        definitions.Should().Contain(x => x.Kind == GameKind.DayZExperimental && x.SteamServerAppId == 1042420);
    }

    [Fact]
    public async Task CoreDataSeeder_repairs_partial_game_definition_data()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        db.GameDefinitions.RemoveRange(db.GameDefinitions.Where(x => x.Kind != GameKind.Arma3));
        await db.SaveChangesAsync();

        (await db.GameDefinitions.CountAsync()).Should().Be(1);

        await CoreDataSeeder.SeedGameDefinitionsAsync(db);

        var definitions = await db.GameDefinitions.OrderBy(x => x.Name).ToListAsync();
        definitions.Should().HaveCount(4);
        definitions.Should().Contain(x => x.Kind == GameKind.ArmaReforger);
        definitions.Should().Contain(x => x.Kind == GameKind.DayZ);
        definitions.Should().Contain(x => x.Kind == GameKind.DayZExperimental);
    }

    [Fact]
    public async Task InitializeSchemaAsync_handles_existing_sqlite_schema_without_migration_history()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using (var setupDb = new ApplicationDbContext(options))
        {
            await setupDb.Database.EnsureCreatedAsync();
        }

        await using var db = new ApplicationDbContext(options);

        var act = () => db.InitializeSchemaAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task InitializeSchemaAsync_adds_missing_workshop_metadata_columns_to_legacy_sqlite_schema()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE "WorkshopMods" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_WorkshopMods" PRIMARY KEY,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    "GameDefinitionId" TEXT NOT NULL,
                    "WorkshopId" TEXT NOT NULL,
                    "Title" TEXT NOT NULL,
                    "LocalPath" TEXT NOT NULL,
                    "InstalledSizeBytes" INTEGER NULL,
                    "LastUpdatedAt" TEXT NULL,
                    "IsServerSide" INTEGER NOT NULL,
                    "IsClientSide" INTEGER NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);

        await db.InitializeSchemaAsync(CancellationToken.None);

        await using var updatedCommand = connection.CreateCommand();
        updatedCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('WorkshopMods') WHERE name = 'RemoteUpdatedAt'";
        var updatedColumnCount = Convert.ToInt32(await updatedCommand.ExecuteScalarAsync());

        await using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('WorkshopMods') WHERE name = 'RemoteVersion'";
        var versionColumnCount = Convert.ToInt32(await versionCommand.ExecuteScalarAsync());

        updatedColumnCount.Should().Be(1);
        versionColumnCount.Should().Be(1);
    }

    [Fact]
    public async Task InitializeSchemaAsync_adds_missing_server_key_sync_columns_to_legacy_sqlite_schema()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE "GameServers" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_GameServers" PRIMARY KEY,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    "ManagedHostId" TEXT NOT NULL,
                    "GameDefinitionId" TEXT NOT NULL,
                    "Name" TEXT NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);

        await db.InitializeSchemaAsync(CancellationToken.None);

        await using var modeCommand = connection.CreateCommand();
        modeCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('GameServers') WHERE name = 'ModKeySyncMode'";
        var modeColumnCount = Convert.ToInt32(await modeCommand.ExecuteScalarAsync());

        await using var pathCommand = connection.CreateCommand();
        pathCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('GameServers') WHERE name = 'CustomKeysDirectory'";
        var pathColumnCount = Convert.ToInt32(await pathCommand.ExecuteScalarAsync());

        modeColumnCount.Should().Be(1);
        pathColumnCount.Should().Be(1);
    }

    [Fact]
    public async Task InitializeSchemaAsync_adds_missing_scheduler_execution_columns_to_legacy_sqlite_schema()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE "ScheduledTasks" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_ScheduledTasks" PRIMARY KEY,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    "GameServerId" TEXT NULL,
                    "Name" TEXT NOT NULL,
                    "ActionKind" INTEGER NOT NULL,
                    "CronExpression" TEXT NOT NULL,
                    "TimeZoneId" TEXT NOT NULL,
                    "IsEnabled" INTEGER NOT NULL,
                    "OptionsJson" TEXT NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);

        await db.InitializeSchemaAsync(CancellationToken.None);

        await using var nextCommand = connection.CreateCommand();
        nextCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ScheduledTasks') WHERE name = 'NextRunAt'";
        var nextColumnCount = Convert.ToInt32(await nextCommand.ExecuteScalarAsync());

        await using var lastCommand = connection.CreateCommand();
        lastCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ScheduledTasks') WHERE name = 'LastRunAt'";
        var lastColumnCount = Convert.ToInt32(await lastCommand.ExecuteScalarAsync());

        await using var resultCommand = connection.CreateCommand();
        resultCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ScheduledTasks') WHERE name = 'LastResult'";
        var resultColumnCount = Convert.ToInt32(await resultCommand.ExecuteScalarAsync());

        nextColumnCount.Should().Be(1);
        lastColumnCount.Should().Be(1);
        resultColumnCount.Should().Be(1);
    }

    [Fact]
    public async Task InitializeSchemaAsync_adds_missing_headless_client_mod_entry_column_to_legacy_sqlite_schema()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE "ModPresetEntries" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_ModPresetEntries" PRIMARY KEY,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    "ModPresetId" TEXT NOT NULL,
                    "WorkshopModId" TEXT NOT NULL,
                    "SortOrder" INTEGER NOT NULL,
                    "IsEnabled" INTEGER NOT NULL,
                    "IsServerSide" INTEGER NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);

        await db.InitializeSchemaAsync(CancellationToken.None);

        await using var verifyCommand = connection.CreateCommand();
        verifyCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ModPresetEntries') WHERE name = 'IsHeadlessClientSide'";
        var columnCount = Convert.ToInt32(await verifyCommand.ExecuteScalarAsync());

        columnCount.Should().Be(1);
    }
}
