using BohemiaServerManager.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class PostgreSqlModelTests
{
    [Fact]
    public void GenerateCreateScript_uses_postgresql_store_types()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=bohemia_server_manager_test;Username=test;Password=test")
            .Options;

        using var db = new ApplicationDbContext(options);

        var script = db.Database.GenerateCreateScript();

        script.Should().Contain("uuid");
        script.Should().Contain("timestamp with time zone");
        script.Should().Contain("boolean");
        script.Should().NotContain("BLOB");
        script.Should().NotContain("AUTOINCREMENT");
    }
}
