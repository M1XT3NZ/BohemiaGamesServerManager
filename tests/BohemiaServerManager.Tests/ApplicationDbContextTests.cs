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
}
