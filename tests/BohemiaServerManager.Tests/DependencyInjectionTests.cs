using BohemiaServerManager.Infrastructure;
using BohemiaServerManager.Infrastructure.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BohemiaServerManager.Tests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public async Task AddInfrastructure_creates_missing_default_sqlite_database()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"bsm-{Guid.NewGuid():N}");

        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:Provider"] = "Sqlite",
                    ["ConnectionStrings:DefaultConnection"] = "Data Source=Data/app.db;Cache=Shared"
                })
                .Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddBohemiaServerManagerInfrastructure(configuration, contentRoot);

            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            await db.InitializeSchemaAsync();

            var databasePath = Path.Combine(contentRoot, "Data", "app.db");
            Directory.Exists(Path.GetDirectoryName(databasePath)).Should().BeTrue();
            File.Exists(databasePath).Should().BeTrue();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(contentRoot))
            {
                Directory.Delete(contentRoot, recursive: true);
            }
        }
    }
}
