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
    public async Task InitializeSchemaAsync_adds_missing_workshop_remote_update_column_to_legacy_sqlite_schema()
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

        await using var verifyCommand = connection.CreateCommand();
        verifyCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('WorkshopMods') WHERE name = 'RemoteUpdatedAt'";
        var columnCount = Convert.ToInt32(await verifyCommand.ExecuteScalarAsync());

        columnCount.Should().Be(1);
    }
}
