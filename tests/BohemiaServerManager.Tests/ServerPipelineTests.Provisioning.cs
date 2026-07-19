using System.Text.Json.Nodes;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Providers;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Core.Validation;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace BohemiaServerManager.Tests;

public sealed partial class ServerPipelineTests
{
    [Fact]
    public async Task CreateAsync_creates_directories_default_config_and_installation_record()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var service = new ServerProvisioningService(db, new ServerCreateRequestValidator());

            var request = CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local");
            var serverId = await service.CreateAsync(request, CancellationToken.None);

            var server = await db.GameServers.Include(x => x.GameDefinition).SingleAsync(x => x.Id == serverId);
            var installation = await db.ServerInstallations.SingleAsync(x => x.GameServerId == serverId);
            var configPath = Path.Combine(request.ConfigurationDirectory, "serverDZ.cfg");

            Directory.Exists(request.InstallationDirectory).Should().BeTrue();
            Directory.Exists(request.SteamCmdDirectory).Should().BeTrue();
            Directory.Exists(request.ProfileDirectory).Should().BeTrue();
            Directory.Exists(request.ConfigurationDirectory).Should().BeTrue();
            File.Exists(configPath).Should().BeTrue();
            File.ReadAllText(configPath).Should().Contain("hostname = \"DayZ local\";");
            server.WorkingDirectory.Should().Be(Path.GetFullPath(request.InstallationDirectory));
            server.ExecutablePath.Should().Be(Path.Combine(server.InstallationDirectory, OperatingSystem.IsWindows() ? "DayZServer_x64.exe" : "DayZServer"));
            installation.RootPath.Should().Be(server.InstallationDirectory);
            installation.ExecutablePath.Should().Be(server.ExecutablePath);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task CreateAsync_writes_reforger_json_config_without_arma_style_defaults()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var service = new ServerProvisioningService(db, new ServerCreateRequestValidator());

            var request = CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local");
            var serverId = await service.CreateAsync(request, CancellationToken.None);

            var server = await db.GameServers.Include(x => x.GameDefinition).SingleAsync(x => x.Id == serverId);
            var provider = new ArmaReforgerServerProvider(new LaunchParameterBuilder());
            var arguments = provider.BuildArguments(server, []);

            File.ReadAllText(Path.Combine(request.ConfigurationDirectory, "server.json")).Should().Contain("\"bindPort\": 2302");
            arguments.Should().StartWith("-config", Path.Combine(request.ConfigurationDirectory, "server.json"));
            arguments.Should().NotContain(x => x.StartsWith("-config=", StringComparison.OrdinalIgnoreCase));
            arguments.Should().NotContain("-port=2302");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Theory]
    [InlineData(GameKind.Arma3, ReleaseBranch.Stable, "server.cfg", "BattlEye = 1;")]
    [InlineData(GameKind.ArmaReforger, ReleaseBranch.Stable, "server.json", "\"scenarioId\": \"{59AD59368755F41A}Missions/21_GM_Eden.conf\"")]
    [InlineData(GameKind.DayZ, ReleaseBranch.Stable, "serverDZ.cfg", "steamQueryPort = 2303;")]
    [InlineData(GameKind.DayZExperimental, ReleaseBranch.Experimental, "serverDZ.cfg", "steamQueryPort = 2303;")]
    public async Task CreateAsync_writes_game_specific_default_config(GameKind gameKind, ReleaseBranch branch, string fileName, string expectedContent)
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var service = new ServerProvisioningService(db, new ServerCreateRequestValidator());

            var request = CreateRequest(root, gameKind, branch, $"{gameKind} local", password: "join-pass", adminPassword: "admin-pass");
            await service.CreateAsync(request, CancellationToken.None);

            var configPath = Path.Combine(request.ConfigurationDirectory, fileName);
            File.Exists(configPath).Should().BeTrue();
            var content = await File.ReadAllTextAsync(configPath);
            content.Should().Contain(expectedContent);
            content.Should().Contain("join-pass");
            content.Should().Contain("admin-pass");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task CreateAsync_rejects_cross_column_port_conflicts()
    {
        var root = CreateTempRoot();
        var secondRoot = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var service = new ServerProvisioningService(db, new ServerCreateRequestValidator());

            await service.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "First server"), CancellationToken.None);
            var conflicting = CreateRequest(secondRoot, GameKind.DayZ, ReleaseBranch.Stable, "Second server", port: 2303, queryPort: 2403, rconPort: 2404);

            var act = () => service.CreateAsync(conflicting, CancellationToken.None);

            await act.Should().ThrowAsync<FluentValidation.ValidationException>()
                .WithMessage("*ports are already assigned*");
        }
        finally
        {
            DeleteTempRoot(root);
            DeleteTempRoot(secondRoot);
        }
    }
}
