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
    public async Task ServerSettingsService_updates_editable_server_settings_and_installation()
    {
        var root = CreateTempRoot();
        var newRoot = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var service = new ServerSettingsService(db, new ServerSettingsUpdateRequestValidator(), new AuditWriter(db));

            await service.UpdateAsync(serverId, new ServerSettingsUpdateRequest(
                "Renamed DayZ",
                "live",
                Path.Combine(newRoot, "server"),
                Path.Combine(newRoot, "steamcmd"),
                Path.Combine(newRoot, "profile"),
                Path.Combine(newRoot, "config"),
                2502,
                2503,
                2504,
                60,
                "0,1",
                "High",
                AutoRestart: false,
                AutoUpdate: true,
                ModKeySyncMode.SymbolicLink,
                Path.Combine(newRoot, "custom-keys"),
                "-custom",
                CreateMissingDirectories: true), "test-user", CancellationToken.None);

            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var installation = await db.ServerInstallations.SingleAsync(x => x.GameServerId == serverId);

            server.Name.Should().Be("Renamed DayZ");
            server.ProfileName.Should().Be("live");
            server.Port.Should().Be(2502);
            server.MaxPlayers.Should().Be(60);
            server.AutoRestart.Should().BeFalse();
            server.ModKeySyncMode.Should().Be(ModKeySyncMode.SymbolicLink);
            server.CustomKeysDirectory.Should().Be(Path.GetFullPath(Path.Combine(newRoot, "custom-keys")));
            server.StartupParameters.Should().Be("-custom");
            Directory.Exists(server.ConfigurationDirectory).Should().BeTrue();
            File.Exists(Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName)).Should().BeTrue();
            installation.RootPath.Should().Be(server.InstallationDirectory);
            installation.ExecutablePath.Should().Be(server.ExecutablePath);
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "SettingsUpdated")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
            DeleteTempRoot(newRoot);
        }
    }

    [Fact]
    public async Task ServerSettingsService_moves_server_to_global_steamcmd_without_deleting_old_folder()
    {
        var root = CreateTempRoot();
        var globalRoot = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var oldSteamCmd = server.SteamCmdDirectory;
            Directory.Exists(oldSteamCmd).Should().BeTrue();
            var globalSteamCmd = Path.Combine(globalRoot, "steamcmd");
            var service = new ServerSettingsService(db, new ServerSettingsUpdateRequestValidator(), new AuditWriter(db));

            await service.UseGlobalSteamCmdDirectoryAsync(serverId, globalSteamCmd, "test-user", CancellationToken.None);

            server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            server.SteamCmdDirectory.Should().Be(Path.GetFullPath(globalSteamCmd));
            Directory.Exists(oldSteamCmd).Should().BeTrue();
            Directory.Exists(globalSteamCmd).Should().BeTrue();
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "SteamCmdDirectoryChanged")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
            DeleteTempRoot(globalRoot);
        }
    }

    [Fact]
    public async Task ServerSettingsService_moves_all_idle_servers_to_global_steamcmd()
    {
        var root = CreateTempRoot();
        var secondRoot = CreateTempRoot();
        var globalRoot = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var firstId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "First server"), CancellationToken.None);
            var secondId = await provisioning.CreateAsync(CreateRequest(secondRoot, GameKind.DayZ, ReleaseBranch.Stable, "Second server", port: 2402, queryPort: 2403, rconPort: 2404), CancellationToken.None);
            var globalSteamCmd = Path.Combine(globalRoot, "steamcmd");
            var service = new ServerSettingsService(db, new ServerSettingsUpdateRequestValidator(), new AuditWriter(db));

            var changed = await service.UseGlobalSteamCmdDirectoryForAllAsync(globalSteamCmd, "test-user", CancellationToken.None);

            changed.Should().Be(2);
            var servers = await db.GameServers.Where(x => x.Id == firstId || x.Id == secondId).ToListAsync();
            servers.Should().OnlyContain(x => x.SteamCmdDirectory == Path.GetFullPath(globalSteamCmd));
            Directory.Exists(globalSteamCmd).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
            DeleteTempRoot(secondRoot);
            DeleteTempRoot(globalRoot);
        }
    }

    [Fact]
    public async Task ServerSettingsService_rejects_port_conflicts()
    {
        var root = CreateTempRoot();
        var secondRoot = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "First server"), CancellationToken.None);
            var secondId = await provisioning.CreateAsync(CreateRequest(secondRoot, GameKind.DayZ, ReleaseBranch.Stable, "Second server", port: 2402, queryPort: 2403, rconPort: 2404), CancellationToken.None);
            var second = await db.GameServers.SingleAsync(x => x.Id == secondId);
            var service = new ServerSettingsService(db, new ServerSettingsUpdateRequestValidator(), new AuditWriter(db));

            var act = () => service.UpdateAsync(secondId, new ServerSettingsUpdateRequest(
                second.Name,
                second.ProfileName,
                second.InstallationDirectory,
                second.SteamCmdDirectory,
                second.ProfileDirectory,
                second.ConfigurationDirectory,
                2303,
                2503,
                2504,
                second.MaxPlayers,
                null,
                null,
                second.AutoRestart,
                second.AutoUpdate,
                second.ModKeySyncMode,
                second.CustomKeysDirectory,
                second.StartupParameters,
                CreateMissingDirectories: false), "test-user", CancellationToken.None);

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
