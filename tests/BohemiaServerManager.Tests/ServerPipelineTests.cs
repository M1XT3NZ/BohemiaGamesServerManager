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

public sealed class ServerPipelineTests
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

    [Fact]
    public async Task StartAsync_rejects_missing_executable_and_keeps_server_stopped()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var processManager = new RecordingProcessManager();
            var commands = CreateCommandService(db, processManager);

            var act = () => commands.StartAsync(serverId, "test-user", CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*Server executable was not found*");
            processManager.StartCalled.Should().BeFalse();
            (await db.GameServers.Where(x => x.Id == serverId).Select(x => x.RuntimeState).SingleAsync()).Should().Be(ServerRuntimeState.Stopped);
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "StartRejected")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task StartAsync_writes_assigned_reforger_addons_to_server_config()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var server = await db.GameServers.Include(x => x.GameDefinition).SingleAsync(x => x.Id == serverId);
            Directory.CreateDirectory(server.InstallationDirectory);
            Directory.CreateDirectory(server.ConfigurationDirectory);
            await File.WriteAllTextAsync(server.ExecutablePath, "");

            var configPath = Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);
            var config = await File.ReadAllTextAsync(configPath);
            config = config.Replace(
                "\"mods\": []",
                """
                "mods": [
                    {
                      "modId": "59673B6FBB95459F",
                      "name": "Old Name",
                      "version": "1.0.5"
                    }
                  ]
                """,
                StringComparison.Ordinal);
            await File.WriteAllTextAsync(configPath, config);

            var mods = CreateModService(db);
            await mods.AddAsync(
                serverId,
                "59673b6fbb95459f",
                "BetterTracers",
                localPath: null,
                isServerSide: false,
                isClientSide: true,
                CancellationToken.None);

            var commands = CreateCommandService(db, new RecordingProcessManager());

            await commands.StartAsync(serverId, "test-user", CancellationToken.None);

            var rootJson = JsonNode.Parse(await File.ReadAllTextAsync(configPath))!.AsObject();
            var addons = rootJson["game"]!["mods"]!.AsArray().Select(x => x!.AsObject()).ToArray();
            addons.Select(x => x["modId"]!.GetValue<string>()).Should().Equal("1111111111111111", "59673B6FBB95459F");
            addons.Select(x => x["name"]!.GetValue<string>()).Should().Equal("Dependency Addon", "BetterTracers");
            addons.Single(x => x["modId"]!.GetValue<string>() == "59673B6FBB95459F")["version"]!.GetValue<string>().Should().Be("3.0.4");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerConfigurationService_returns_reforger_scenarios_from_assigned_addons()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var mods = CreateModService(db);
            await mods.AddAsync(
                serverId,
                "59673b6fbb95459f",
                null,
                localPath: null,
                isServerSide: false,
                isClientSide: true,
                CancellationToken.None);
            var configuration = new ServerConfigurationService(db, new FixedReforgerWorkshopResolver());

            var scenarios = await configuration.GetReforgerScenarioPresetsAsync(serverId, CancellationToken.None);

            scenarios.Should().ContainSingle(x =>
                x.AddonId == "59673B6FBB95459F"
                && x.ScenarioId == "{ABCDEF0123456789}Missions/Test.conf"
                && x.Name == "Test Scenario");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task UpdateAsync_uses_global_steam_credentials_and_refreshes_installation()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            Directory.CreateDirectory(server.InstallationDirectory);
            await File.WriteAllTextAsync(server.ExecutablePath, "");

            var steamCmd = new RecordingSteamCmdService("build-123");
            var consoleBuffer = new ServerConsoleBuffer();
            var notifier = new RecordingRealtimeNotifier();
            var commands = CreateCommandService(
                db,
                new RecordingProcessManager(),
                steamCmd,
                new FixedSteamCredentialStore("steam-user", "steam-password", "12345"),
                consoleBuffer,
                notifier);

            await commands.UpdateAsync(serverId, "test-user", CancellationToken.None);

            steamCmd.LastRequest.Should().NotBeNull();
            steamCmd.LastRequest!.LoginName.Should().Be("steam-user");
            steamCmd.LastRequest.Password.Should().Be("steam-password");
            steamCmd.LastRequest.SteamGuardCode.Should().Be("12345");

            var refreshed = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var installation = await db.ServerInstallations.SingleAsync(x => x.GameServerId == serverId);
            refreshed.UpdateStatus.Should().Be(ServerUpdateStatus.Current);
            refreshed.InstalledBuildId.Should().Be("build-123");
            installation.InstalledBuildId.Should().Be("build-123");
            installation.ExecutablePath.Should().Be(server.ExecutablePath);
            consoleBuffer.GetRecent(serverId, 10).Should().Contain(x => x.Line == "Success");
            notifier.ConsoleLines.Should().ContainSingle(x => x.Line == "Success");

            var execution = await db.TaskExecutions.SingleAsync(x => x.GameServerId == serverId && x.ActionKind == ScheduledActionKind.UpdateServer);
            execution.State.Should().Be(TaskExecutionState.Succeeded);
            execution.ResultMessage.Should().Be("SteamCMD update completed.");
            (await db.TaskExecutionLogEntries.CountAsync(x => x.TaskExecutionId == execution.Id)).Should().BeGreaterThan(0);
            var stages = await db.TaskExecutionStages
                .Where(x => x.TaskExecutionId == execution.Id)
                .OrderBy(x => x.SortOrder)
                .ToListAsync();
            stages.Select(x => x.StageKind).Should().Equal(OperationTimelineService.StandardUpdateStages);
            stages.Single(x => x.StageKind == OperationStageKind.SteamLogin).State.Should().Be(TaskExecutionState.Succeeded);
            stages.Single(x => x.StageKind == OperationStageKind.ServerFileUpdate).State.Should().Be(TaskExecutionState.Succeeded);
            stages.Single(x => x.StageKind == OperationStageKind.WorkshopBatchUpdate).State.Should().Be(TaskExecutionState.Skipped);
            stages.Single(x => x.StageKind == OperationStageKind.ConfigValidation).State.Should().Be(TaskExecutionState.Succeeded);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task UpdateAsync_records_failed_execution_when_steamcmd_reports_failure()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            Directory.CreateDirectory(server.InstallationDirectory);
            await File.WriteAllTextAsync(server.ExecutablePath, "");
            var consoleBuffer = new ServerConsoleBuffer();

            var commands = CreateCommandService(
                db,
                new RecordingProcessManager(),
                new RecordingSteamCmdService(null) { EmitFailure = true },
                new FixedSteamCredentialStore("anonymous", null, null),
                consoleBuffer);

            await commands.UpdateAsync(serverId, "test-user", CancellationToken.None);

            var refreshed = await db.GameServers.SingleAsync(x => x.Id == serverId);
            refreshed.UpdateStatus.Should().Be(ServerUpdateStatus.Failed);
            refreshed.RuntimeState.Should().Be(ServerRuntimeState.Stopped);
            consoleBuffer.GetRecent(serverId, 10).Should().Contain(x => x.IsError && x.Line.Contains("failed", StringComparison.OrdinalIgnoreCase));

            var execution = await db.TaskExecutions.SingleAsync(x => x.GameServerId == serverId && x.ActionKind == ScheduledActionKind.UpdateServer);
            execution.State.Should().Be(TaskExecutionState.Failed);
            execution.ResultMessage.Should().Contain("SteamCMD reported a failure");
            var fileUpdateStage = await db.TaskExecutionStages.SingleAsync(x => x.TaskExecutionId == execution.Id && x.StageKind == OperationStageKind.ServerFileUpdate);
            fileUpdateStage.State.Should().Be(TaskExecutionState.Failed);
            fileUpdateStage.FailureMessage.Should().Contain("SteamCMD reported a failure");
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "UpdateFailed")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task UpdateAsync_retries_retryable_steamcmd_failure()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            Directory.CreateDirectory(server.InstallationDirectory);
            await File.WriteAllTextAsync(server.ExecutablePath, "");
            var steamCmd = new RecordingSteamCmdService("build-123") { TransientInstallFailuresRemaining = 1 };
            var consoleBuffer = new ServerConsoleBuffer();
            var commands = CreateCommandService(
                db,
                new RecordingProcessManager(),
                steamCmd,
                new FixedSteamCredentialStore("anonymous", null, null),
                consoleBuffer);

            await commands.UpdateAsync(serverId, "test-user", CancellationToken.None);

            steamCmd.InstallAttemptCount.Should().Be(2);
            (await db.GameServers.Where(x => x.Id == serverId).Select(x => x.UpdateStatus).SingleAsync()).Should().Be(ServerUpdateStatus.Current);
            consoleBuffer.GetRecent(serverId, 20).Should().Contain(x => x.Line.Contains("Retrying attempt 2", StringComparison.OrdinalIgnoreCase));
            var execution = await db.TaskExecutions.SingleAsync(x => x.GameServerId == serverId && x.ActionKind == ScheduledActionKind.UpdateServer);
            execution.State.Should().Be(TaskExecutionState.Succeeded);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task UpdateAsync_records_steam_guard_required_event_when_prompt_is_seen()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            Directory.CreateDirectory(server.InstallationDirectory);
            await File.WriteAllTextAsync(server.ExecutablePath, "");

            var commands = CreateCommandService(
                db,
                new RecordingProcessManager(),
                new RecordingSteamCmdService("build-123") { EmitSteamGuardPrompt = true },
                new FixedSteamCredentialStore("steam-user", "steam-password", null));

            await commands.UpdateAsync(serverId, "test-user", CancellationToken.None);

            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "SteamGuardRequired")).Should().BeTrue();
            var execution = await db.TaskExecutions.SingleAsync(x => x.GameServerId == serverId && x.ActionKind == ScheduledActionKind.UpdateServer);
            execution.State.Should().Be(TaskExecutionState.Succeeded);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void UpdateOperationCoordinator_tracks_and_cancels_running_update()
    {
        var coordinator = new UpdateOperationCoordinator();
        var serverId = Guid.NewGuid();

        var token = coordinator.Begin(serverId);

        coordinator.IsRunning(serverId).Should().BeTrue();
        coordinator.Cancel(serverId).Should().BeTrue();
        token.IsCancellationRequested.Should().BeTrue();

        coordinator.Complete(serverId);
        coordinator.IsRunning(serverId).Should().BeFalse();
        coordinator.Cancel(serverId).Should().BeFalse();
    }

    [Fact]
    public async Task EnsureOperationalSchemaAsync_creates_missing_operation_stage_table_for_existing_sqlite_database()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        await db.Database.ExecuteSqlRawAsync("""DROP TABLE "TaskExecutionLogEntries";""");
        await db.Database.ExecuteSqlRawAsync("""DROP TABLE "TaskExecutionStages";""");

        await db.EnsureOperationalSchemaAsync(CancellationToken.None);

        var execution = new TaskExecution
        {
            ActionKind = ScheduledActionKind.UpdateMods,
            State = TaskExecutionState.Running,
            ResultMessage = "Testing schema repair."
        };
        execution.Stages.Add(new TaskExecutionStage
        {
            StageKind = OperationStageKind.WorkshopBatchUpdate,
            State = TaskExecutionState.Running,
            SortOrder = 10,
            Message = "Testing repaired table."
        });
        db.TaskExecutions.Add(execution);
        await db.SaveChangesAsync();

        (await db.TaskExecutionStages.CountAsync()).Should().Be(1);
        db.TaskExecutionLogEntries.Add(new TaskExecutionLogEntry
        {
            TaskExecutionId = execution.Id,
            Sequence = 1,
            Line = "Recovered schema log line."
        });
        await db.SaveChangesAsync();
        (await db.TaskExecutionLogEntries.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task UpdateAsync_is_not_cancelled_by_caller_token_after_start()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            Directory.CreateDirectory(server.InstallationDirectory);
            await File.WriteAllTextAsync(server.ExecutablePath, "");
            using var caller = new CancellationTokenSource();
            var steamCmd = new RecordingSteamCmdService("build-123")
            {
                OnInstallStarted = () => caller.Cancel()
            };
            var commands = CreateCommandService(db, new RecordingProcessManager(), steamCmd);

            await commands.UpdateAsync(serverId, "test-user", caller.Token);

            var execution = await db.TaskExecutions.SingleAsync(x => x.GameServerId == serverId && x.ActionKind == ScheduledActionKind.UpdateServer);
            execution.State.Should().Be(TaskExecutionState.Succeeded);
            (await db.GameServers.Where(x => x.Id == serverId).Select(x => x.UpdateStatus).SingleAsync()).Should().Be(ServerUpdateStatus.Current);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task DeleteAsync_removes_managed_server_and_owned_files()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var commands = CreateCommandService(db, new RecordingProcessManager());

            await commands.DeleteAsync(serverId, "test-user", CancellationToken.None);

            (await db.GameServers.AnyAsync(x => x.Id == serverId)).Should().BeFalse();
            (await db.ServerInstallations.AnyAsync(x => x.GameServerId == serverId)).Should().BeFalse();
            Directory.Exists(Path.Combine(root, "server")).Should().BeFalse();
            Directory.Exists(Path.Combine(root, "config")).Should().BeFalse();
            Directory.Exists(Path.Combine(root, "profile")).Should().BeFalse();
            Directory.Exists(Path.Combine(root, "steamcmd")).Should().BeFalse();
            (await db.AuditLogEntries.AnyAsync(x => x.Action == "DeleteServer" && x.Result == "Succeeded")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task DeleteAsync_keeps_shared_paths_used_by_another_server()
    {
        var root = CreateTempRoot();
        var secondRoot = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var sharedSteamCmd = Path.Combine(root, "steamcmd");
            await provisioning.CreateAsync(
                CreateRequest(secondRoot, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local", port: 2402, queryPort: 2403, rconPort: 2404)
                    with { SteamCmdDirectory = sharedSteamCmd },
                CancellationToken.None);
            var commands = CreateCommandService(db, new RecordingProcessManager());

            await commands.DeleteAsync(serverId, "test-user", CancellationToken.None);

            Directory.Exists(Path.Combine(root, "server")).Should().BeFalse();
            Directory.Exists(Path.Combine(root, "config")).Should().BeFalse();
            Directory.Exists(Path.Combine(root, "profile")).Should().BeFalse();
            Directory.Exists(sharedSteamCmd).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
            DeleteTempRoot(secondRoot);
        }
    }

    [Fact]
    public async Task ReconcileStateAsync_marks_missing_running_process_as_crashed_and_clears_uptime()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            server.RuntimeState = ServerRuntimeState.Running;
            server.StartedAt = DateTimeOffset.UtcNow.AddHours(-2);
            server.LastKnownProcessId = 1234;
            await db.SaveChangesAsync();
            var commands = CreateCommandService(db, new RecordingProcessManager());

            await commands.ReconcileStateAsync(serverId, "test-user", CancellationToken.None);

            var refreshed = await db.GameServers.SingleAsync(x => x.Id == serverId);
            refreshed.RuntimeState.Should().Be(ServerRuntimeState.Crashed);
            refreshed.StartedAt.Should().BeNull();
            refreshed.LastKnownProcessId.Should().BeNull();
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "StateReconciled")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ReconcileStateAsync_recovers_running_process_snapshot()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var startedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
            var processManager = new RecordingProcessManager
            {
                Snapshot = new ProcessSnapshot(777, true, 3, 1024, 8, startedAt, null)
            };
            var commands = CreateCommandService(db, processManager);

            await commands.ReconcileStateAsync(serverId, "test-user", CancellationToken.None);

            var refreshed = await db.GameServers.SingleAsync(x => x.Id == serverId);
            refreshed.RuntimeState.Should().Be(ServerRuntimeState.Running);
            refreshed.LastKnownProcessId.Should().Be(777);
            refreshed.StartedAt.Should().Be(startedAt);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_validates_saves_and_restores_revisions()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var invalid = await service.SaveAsync(serverId, "{ invalid json", "test-user", CancellationToken.None);
            invalid.IsValid.Should().BeFalse();

            var original = await service.ReadAsync(serverId, CancellationToken.None);
            var valid = await service.SaveAsync(serverId, original.Replace("Reforger local", "Changed Reforger", StringComparison.Ordinal), "test-user", CancellationToken.None);
            valid.IsValid.Should().BeTrue();

            var revisions = await service.GetRevisionsAsync(serverId, CancellationToken.None);
            revisions.Should().ContainSingle();

            var restored = await service.RestoreRevisionAsync(serverId, revisions.Single().Id, "test-user", CancellationToken.None);
            restored.Should().Contain("Reforger local");
            (await service.ReadAsync(serverId, CancellationToken.None)).Should().Contain("Reforger local");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_common_form_updates_cfg_values_and_creates_revision()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveCommonAsync(serverId, new ConfigurationCommonModel(
                "Changed DayZ",
                "join",
                "admin",
                50,
                2302,
                27016,
                2304), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("hostname = \"Changed DayZ\";");
            content.Should().Contain("password = \"join\";");
            content.Should().Contain("passwordAdmin = \"admin\";");
            content.Should().Contain("maxPlayers = 50;");
            content.Should().Contain("steamQueryPort = 27016;");
            (await service.GetRevisionsAsync(serverId, CancellationToken.None)).Should().ContainSingle();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_common_form_updates_reforger_json_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveCommonAsync(serverId, new ConfigurationCommonModel(
                "Changed Reforger",
                "join",
                "admin",
                64,
                2001,
                2002,
                2003), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("\"bindPort\": 2001");
            content.Should().Contain("\"port\": 2002");
            content.Should().Contain("\"name\": \"Changed Reforger\"");
            content.Should().Contain("\"maxPlayers\": 64");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_game_form_updates_arma3_cfg_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.Arma3,
                new Arma3ConfigurationModel(
                    ServerName: "Changed Arma",
                    Password: "join",
                    AdminPassword: "admin",
                    ServerCommandPassword: "command",
                    MaxPlayers: 80,
                    Persistent: false,
                    BattleEye: true,
                    VerifySignatures: 2,
                    AllowedFilePatching: 1,
                    KickDuplicate: true,
                    Loopback: false,
                    Upnp: false,
                    DrawingInMap: true,
                    DisableRemoteSensors: true,
                    Netlog: true,
                    StatisticsEnabled: false,
                    VoteMissionPlayers: 2,
                    VoteThreshold: 0.5,
                    VotingTimeout: 70,
                    RoleTimeout: 80,
                    BriefingTimeout: 90,
                    DebriefingTimeout: 100,
                    LobbyIdleTimeout: 110,
                    VonEnabled: false,
                    VonCodecQuality: 15,
                    MotdText: "Read the rules",
                    MotdInterval: 10,
                    Difficulty: "custom",
                    MissionTemplate: "Altis",
                    MissionWhitelistCsv: "Altis, Stratis",
                    AdminsCsv: "76561198000000000",
                    HeadlessClientsCsv: "127.0.0.1",
                    LocalClientsCsv: "127.0.0.1",
                    MaxPing: 250,
                    MaxDesync: 150,
                    MaxPacketLoss: 20,
                    DisconnectTimeout: 30,
                    AllowedLoadFileExtensionsCsv: "sqf, txt",
                    AllowedPreprocessFileExtensionsCsv: "sqf, hpp",
                    AllowedHtmlLoadExtensionsCsv: "html, htm",
                    AllowedHtmlLoadUrisCsv: "https://example.test",
                    FilePatchingExceptionsCsv: "76561198000000000",
                    MissionClassName: "Mission1",
                    MissionParameters: """
                        autoLoadLastGame = 60;
                        LogLevel = 2;
                        A3A_logDebugConsole = 1;
                        """,
                    DifficultyProfile: new Arma3DifficultyProfileModel(
                        ManageProfileDifficulty: true,
                        AiLevelPreset: 3,
                        SkillAI: 0.75,
                        PrecisionAI: 0.35,
                        ReducedDamage: false,
                        GroupIndicators: true,
                        FriendlyTags: true,
                        EnemyTags: false,
                        DetectedMines: true,
                        Commands: true,
                        Waypoints: true,
                        WeaponInfo: true,
                        StanceIndicator: true,
                        StaminaBar: true,
                        WeaponCrosshair: false,
                        VisionAid: false,
                        ThirdPersonView: true,
                        CameraShake: true,
                        ScoreTable: true,
                        DeathMessages: true,
                        VonID: true,
                        MapContent: false,
                        AutoReport: false,
                        MultipleSaves: true)),
                null,
                null), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("hostname = \"Changed Arma\";");
            content.Should().Contain("persistent = 0;");
            content.Should().Contain("allowedFilePatching = 1;");
            content.Should().Contain("serverCommandPassword = \"command\";");
            content.Should().Contain("kickDuplicate = 1;");
            content.Should().Contain("disableRemoteSensors = 1;");
            content.Should().Contain("statisticsEnabled = 0;");
            content.Should().Contain("maxPing = 250;");
            content.Should().Contain("allowedLoadFileExtensions[]");
            content.Should().Contain("disableVoN = 1;");
            content.Should().Contain("class Missions");
            content.Should().Contain("class Mission1");
            content.Should().Contain("template = \"Altis\";");
            content.Should().Contain("difficulty = \"Custom\";");
            content.Should().Contain("class Params");
            content.Should().Contain("autoLoadLastGame = 60;");
            content.Should().Contain("LogLevel = 2;");
            content.Should().Contain("Read the rules");
            var form = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            form.Arma3!.ServerName.Should().Be("Changed Arma");
            form.Arma3.VonEnabled.Should().BeFalse();
            form.Arma3.AdminsCsv.Should().Contain("76561198000000000");
            form.Arma3.MissionWhitelistCsv.Should().Contain("Stratis");
            form.Arma3.MissionClassName.Should().Be("Mission1");
            form.Arma3.MissionParameters.Should().Contain("A3A_logDebugConsole = 1;");
            form.Arma3.DifficultyProfile.Should().NotBeNull();
            form.Arma3.DifficultyProfile!.ManageProfileDifficulty.Should().BeTrue();
            form.Arma3.DifficultyProfile.SkillAI.Should().Be(0.75);
            var profilePath = Path.Combine(root, "profile", "default.Arma3Profile");
            File.Exists(profilePath).Should().BeTrue();
            var profileContent = await File.ReadAllTextAsync(profilePath);
            profileContent.Should().Contain("class DifficultyPresets");
            profileContent.Should().Contain("aiLevelPreset = 3;");
            profileContent.Should().Contain("skillAI = 0.75;");
            profileContent.Should().Contain("precisionAI = 0.35;");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_arma3_mission_form_updates_multiple_missions_and_preserves_unmanaged_classes()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);
            await service.SaveAsync(serverId, """
                hostname = "Arma";
                password = "";
                passwordAdmin = "";
                serverCommandPassword = "";
                maxPlayers = 32;
                class Missions
                {
                    class Mission1
                    {
                        template = "First.Altis";
                        difficulty = "Regular";
                    };
                    class CustomUnmanaged
                    {
                        note = "preserve me";
                    };
                    class Mission2
                    {
                        template = "Second.Altis";
                        difficulty = "Veteran";
                    };
                };
                """, "test-user", CancellationToken.None);

            var readForm = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            readForm.Arma3!.Missions.Should().HaveCount(2);
            readForm.Arma3.Missions.Select(x => x.ClassName).Should().Equal("Mission1", "Mission2");

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.Arma3,
                new Arma3ConfigurationModel(
                    ServerName: "Arma",
                    Password: "",
                    AdminPassword: "",
                    ServerCommandPassword: "",
                    MaxPlayers: 32,
                    Persistent: true,
                    BattleEye: true,
                    VerifySignatures: 2,
                    AllowedFilePatching: 0,
                    KickDuplicate: true,
                    Loopback: false,
                    Upnp: false,
                    DrawingInMap: true,
                    DisableRemoteSensors: false,
                    Netlog: false,
                    StatisticsEnabled: true,
                    VoteMissionPlayers: 1,
                    VoteThreshold: 0.33,
                    VotingTimeout: 60,
                    RoleTimeout: 90,
                    BriefingTimeout: 60,
                    DebriefingTimeout: 45,
                    LobbyIdleTimeout: 300,
                    VonEnabled: true,
                    VonCodecQuality: 20,
                    MotdText: "Welcome",
                    MotdInterval: 5,
                    Difficulty: "Veteran",
                    MissionTemplate: "SecondUpdated.Altis",
                    MissionWhitelistCsv: "",
                    AdminsCsv: "",
                    HeadlessClientsCsv: "",
                    LocalClientsCsv: "",
                    MaxPing: 0,
                    MaxDesync: 0,
                    MaxPacketLoss: 0,
                    DisconnectTimeout: 5,
                    AllowedLoadFileExtensionsCsv: "",
                    AllowedPreprocessFileExtensionsCsv: "",
                    AllowedHtmlLoadExtensionsCsv: "",
                    AllowedHtmlLoadUrisCsv: "",
                    FilePatchingExceptionsCsv: "",
                    MissionClassName: "Mission2",
                    MissionParameters: "updated = 1;",
                    Missions:
                    [
                        new Arma3MissionConfigurationModel("Mission2", "SecondUpdated.Altis", "Veteran", "updated = 1;"),
                        new Arma3MissionConfigurationModel("Mission3", "Third.Stratis", "Recruit", "third = 3;")
                    ]),
                null,
                null), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().NotContain("First.Altis");
            content.Should().Contain("class CustomUnmanaged");
            content.Should().Contain("note = \"preserve me\";");
            content.Should().Contain("class Mission2");
            content.Should().Contain("template = \"SecondUpdated.Altis\";");
            content.Should().Contain("class Mission3");
            content.IndexOf("class Mission2", StringComparison.Ordinal).Should().BeLessThan(content.IndexOf("class Mission3", StringComparison.Ordinal));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_game_form_updates_dayz_cfg_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.DayZ,
                null,
                new DayZConfigurationModel(
                    "Changed DayZ",
                    "join",
                    "admin",
                    55,
                    QueryPort: 27018,
                    VerifySignatures: 2,
                    ForceSameBuild: true,
                    VonEnabled: false,
                    VonCodecQuality: 12,
                    ThirdPersonEnabled: false,
                    CrosshairEnabled: false,
                    ServerTime: "2026/07/13/12/00",
                    ServerTimeAcceleration: 4,
                    ServerNightTimeAcceleration: 8,
                    ServerTimePersistent: true,
                    LoginQueueConcurrentPlayers: 7,
                    LoginQueueMaxPlayers: 900,
                    InstanceId: 42,
                    StorageAutoFix: false,
                    MissionTemplate: "dayzOffline.enoch"),
                null), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("hostname = \"Changed DayZ\";");
            content.Should().Contain("steamQueryPort = 27018;");
            content.Should().Contain("disableVoN = 1;");
            content.Should().Contain("disable3rdPerson = 1;");
            content.Should().Contain("template = \"dayzOffline.enoch\";");
            var form = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            form.DayZ!.MissionTemplate.Should().Be("dayzOffline.enoch");
            form.DayZ.ThirdPersonEnabled.Should().BeFalse();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ConfigurationService_game_form_updates_reforger_json_values()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.ArmaReforger, ReleaseBranch.Stable, "Reforger local"), CancellationToken.None);
            var service = new ServerConfigurationService(db);

            var result = await service.SaveGameFormAsync(serverId, new GameConfigurationFormModel(
                GameKind.ArmaReforger,
                null,
                null,
                new ReforgerConfigurationModel(
                    "Changed Reforger",
                    "join",
                    "admin",
                    48,
                    "0.0.0.0",
                    2101,
                    "example.test",
                    2101,
                    "0.0.0.0",
                    2102,
                    "127.0.0.1",
                    2103,
                    2,
                    "{abc}Missions/test.conf",
                    Visible: false,
                    "PLATFORM_PC, PLATFORM_XBL")), "test-user", CancellationToken.None);

            result.IsValid.Should().BeTrue();
            var content = await service.ReadAsync(serverId, CancellationToken.None);
            content.Should().Contain("\"bindPort\": 2101");
            content.Should().Contain("\"publicAddress\": \"example.test\"");
            content.Should().Contain("\"scenarioId\": \"{abc}Missions/test.conf\"");
            content.Should().Contain("\"visible\": false");
            var form = await service.ReadGameFormAsync(serverId, CancellationToken.None);
            form.Reforger!.ScenarioId.Should().Be("{abc}Missions/test.conf");
            form.Reforger.RconMaxClients.Should().Be(2);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ReadinessService_reports_missing_executable_before_start()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var readiness = new ServerReadinessService(db, new ServerConfigurationService(db));

            var items = await readiness.GetAsync(serverId, CancellationToken.None);

            items.Should().Contain(x => x.Name == "Server executable" && !x.IsReady);
            items.Should().Contain(x => x.Name == "Configuration validation" && x.IsReady);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerLogService_lists_and_reads_logs_only_inside_server_roots()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var logPath = Path.Combine(server.ProfileDirectory, "server.rpt");
            var blockedPath = Path.Combine(root, "outside.log");
            await File.WriteAllTextAsync(logPath, "line one\nline two");
            await File.WriteAllTextAsync(blockedPath, "outside");
            var service = new ServerLogService(db);

            var logs = await service.GetLogFilesAsync(serverId, CancellationToken.None);
            var content = await service.ReadLogFileAsync(serverId, logPath, 1024, CancellationToken.None);
            var readOutside = () => service.ReadLogFileAsync(serverId, blockedPath, 1024, CancellationToken.None);

            logs.Should().ContainSingle(x => x.FullPath == Path.GetFullPath(logPath));
            logs.Should().NotContain(x => x.FullPath == Path.GetFullPath(blockedPath));
            content.Should().Contain("line two");
            await readOutside.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*outside the approved server folders*");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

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

    [Fact]
    public async Task ServerModService_adds_toggles_and_removes_mods()
    {
        var root = CreateTempRoot();
        var modOne = Path.Combine(root, "mods", "@one");
        var modTwo = Path.Combine(root, "mods", "@two");
        Directory.CreateDirectory(modOne);
        Directory.CreateDirectory(modTwo);
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = CreateModService(db);

            await service.AddAsync(serverId, "123", "One", modOne, isServerSide: false, isClientSide: true, CancellationToken.None);
            await service.AddAsync(serverId, "456", "Two", modTwo, isServerSide: true, isClientSide: false, CancellationToken.None);
            var preset = await service.GetAsync(serverId, CancellationToken.None);

            preset.Entries.Should().HaveCount(2);
            preset.Entries.Select(x => x.WorkshopId).Should().Equal("123", "456");
            preset.Entries.Should().OnlyContain(x => x.LocalPathExists);

            await service.ToggleAsync(preset.Entries[0].EntryId, false, CancellationToken.None);
            preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries[0].IsEnabled.Should().BeFalse();

            await service.RemoveAsync(preset.Entries[0].EntryId, CancellationToken.None);
            preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Should().ContainSingle(x => x.WorkshopId == "456");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Assigned_mod_preset_contributes_to_arma_launch_arguments_and_readiness()
    {
        var root = CreateTempRoot();
        var clientMod = Path.Combine(root, "mods", "@client");
        var serverMod = Path.Combine(root, "mods", "@server");
        Directory.CreateDirectory(clientMod);
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = CreateModService(db);
            await service.AddAsync(serverId, "123", "Client", clientMod, isServerSide: false, isClientSide: true, CancellationToken.None);
            await service.AddAsync(serverId, "456", "Server", serverMod, isServerSide: true, isClientSide: false, CancellationToken.None);

            var server = await db.GameServers
                .Include(x => x.GameDefinition)
                .Include(x => x.ModAssignments)
                    .ThenInclude(x => x.ModPreset)
                        .ThenInclude(x => x!.Entries)
                            .ThenInclude(x => x.WorkshopMod)
                .SingleAsync(x => x.Id == serverId);
            var provider = new Arma3ServerProvider(new LaunchParameterBuilder());

            var args = provider.BuildArguments(server, []);

            args.Should().Contain("-name=default");
            args.Should().Contain("-mod=" + clientMod);
            args.Should().Contain("-serverMod=" + serverMod);

            var readiness = await new ServerReadinessService(db, new ServerConfigurationService(db)).GetAsync(serverId, CancellationToken.None);
            readiness.Should().Contain(x => x.Name == "Enabled mod paths" && !x.IsReady && x.Message.Contains("Server", StringComparison.Ordinal));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Arma3_headless_client_mod_entries_use_clientMod_launch_argument()
    {
        var root = CreateTempRoot();
        var clientMod = Path.Combine(root, "mods", "@client");
        var headlessMod = Path.Combine(root, "mods", "@headless");
        var serverMod = Path.Combine(root, "mods", "@server");
        Directory.CreateDirectory(clientMod);
        Directory.CreateDirectory(headlessMod);
        Directory.CreateDirectory(serverMod);
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var service = CreateModService(db);
            await service.AddAsync(serverId, "123", "Client", clientMod, isServerSide: false, isClientSide: true, CancellationToken.None);
            await service.AddAsync(serverId, "456", "Headless", headlessMod, isServerSide: false, isClientSide: true, CancellationToken.None, isHeadlessClientSide: true);
            await service.AddAsync(serverId, "789", "Server", serverMod, isServerSide: true, isClientSide: false, CancellationToken.None);

            var server = await db.GameServers
                .Include(x => x.GameDefinition)
                .Include(x => x.ModAssignments)
                    .ThenInclude(x => x.ModPreset)
                        .ThenInclude(x => x!.Entries)
                            .ThenInclude(x => x.WorkshopMod)
                .SingleAsync(x => x.Id == serverId);
            var provider = new Arma3ServerProvider(new LaunchParameterBuilder());

            var args = provider.BuildArguments(server, []);

            args.Should().Contain("-mod=" + clientMod);
            args.Should().Contain("-clientMod=" + headlessMod);
            args.Should().Contain("-serverMod=" + serverMod);
            var preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Should().ContainSingle(x => x.WorkshopId == "456" && x.IsHeadlessClientSide);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_updates_workshop_mod_with_global_credentials_and_streams_output()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.Include(x => x.GameDefinition).SingleAsync(x => x.Id == serverId);
            var steamCmd = new RecordingSteamCmdService(null);
            var consoleBuffer = new ServerConsoleBuffer();
            var notifier = new RecordingRealtimeNotifier();
            var service = CreateModService(
                db,
                steamCmd,
                new FixedSteamCredentialStore("steam-user", "steam-password", "654321"),
                consoleBuffer,
                notifier);

            await service.AddAsync(serverId, "123", "Mod One", null, isServerSide: false, isClientSide: true, CancellationToken.None);
            var entryId = (await service.GetAsync(serverId, CancellationToken.None)).Entries.Single().EntryId;

            await service.UpdateModAsync(serverId, entryId, CancellationToken.None);

            steamCmd.LastWorkshopRequest.Should().NotBeNull();
            steamCmd.LastWorkshopRequest!.WorkshopAppId.Should().Be(server.GameDefinition!.SteamWorkshopAppId);
            steamCmd.LastWorkshopRequest.WorkshopIds.Should().Equal("123");
            steamCmd.LastWorkshopRequest.DownloadDirectory.Should().Be(Path.Combine(server.InstallationDirectory, "workshop"));
            steamCmd.LastWorkshopRequest.LoginName.Should().Be("steam-user");
            steamCmd.LastWorkshopRequest.Password.Should().Be("steam-password");
            steamCmd.LastWorkshopRequest.SteamGuardCode.Should().Be("654321");

            var mod = await db.WorkshopMods.SingleAsync(x => x.WorkshopId == "123");
            mod.LocalPath.Should().Be(Path.Combine(server.InstallationDirectory, "workshop", "steamapps", "workshop", "content", server.GameDefinition.SteamWorkshopAppId!.Value.ToString(), "123"));
            mod.LastUpdatedAt.Should().NotBeNull();
            var preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Single().UpdateState.Should().Be(WorkshopModUpdateState.Current);
            consoleBuffer.GetRecent(serverId, 10).Should().Contain(x => x.Line == "Workshop success");
            notifier.ConsoleLines.Should().ContainSingle(x => x.Line == "Workshop success");
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "ModUpdated")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_updates_enabled_workshop_mods_in_one_steamcmd_session_and_records_item_failures()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.Include(x => x.GameDefinition).SingleAsync(x => x.Id == serverId);
            var steamCmd = new RecordingSteamCmdService(null) { FailedWorkshopId = "456" };
            var service = CreateModService(db, steamCmd);

            await service.AddAsync(serverId, "123", "Mod One", null, isServerSide: false, isClientSide: true, CancellationToken.None);
            await service.AddAsync(serverId, "456", "Mod Two", null, isServerSide: false, isClientSide: true, CancellationToken.None);

            await service.UpdateEnabledModsAsync(serverId, CancellationToken.None);

            steamCmd.WorkshopDownloadCount.Should().Be(SteamCmdRetryPolicy.DefaultMaximumAttempts);
            steamCmd.LastWorkshopRequest.Should().NotBeNull();
            steamCmd.LastWorkshopRequest!.WorkshopIds.Should().Equal("123", "456");

            var first = await db.WorkshopMods.SingleAsync(x => x.WorkshopId == "123");
            first.LocalPath.Should().Be(Path.Combine(server.InstallationDirectory, "workshop", "steamapps", "workshop", "content", server.GameDefinition!.SteamWorkshopAppId!.Value.ToString(), "123"));
            first.LastUpdatedAt.Should().NotBeNull();

            var second = await db.WorkshopMods.SingleAsync(x => x.WorkshopId == "456");
            second.LocalPath.Should().BeEmpty();
            second.LastUpdatedAt.Should().BeNull();
            var preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Single(x => x.WorkshopId == "123").UpdateState.Should().Be(WorkshopModUpdateState.Current);
            preset.Entries.Single(x => x.WorkshopId == "456").UpdateState.Should().Be(WorkshopModUpdateState.Failed);
            preset.Entries.Single(x => x.WorkshopId == "456").LastUpdateMessage.Should().Contain("could not be downloaded");
            var events = await db.ServerEvents
                .Where(x => x.GameServerId == serverId && x.EventType == "ModUpdateFailed")
                .ToListAsync();
            events.Should().Contain(x => x.Message.Contains("456", StringComparison.Ordinal));

            steamCmd.FailedWorkshopId = null;
            var retried = await service.UpdateFailedModsAsync(serverId, CancellationToken.None);

            retried.Should().Be(1);
            steamCmd.LastWorkshopRequest!.WorkshopIds.Should().Equal("456");
            preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Single(x => x.WorkshopId == "456").UpdateState.Should().Be(WorkshopModUpdateState.Current);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_retries_retryable_workshop_failure()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var steamCmd = new RecordingSteamCmdService(null) { TransientWorkshopFailuresRemaining = 1 };
            var consoleBuffer = new ServerConsoleBuffer();
            var service = CreateModService(db, steamCmd, consoleBuffer: consoleBuffer);

            await service.AddAsync(serverId, "123", "Mod One", null, isServerSide: false, isClientSide: true, CancellationToken.None);

            await service.UpdateEnabledModsAsync(serverId, CancellationToken.None);

            steamCmd.WorkshopDownloadCount.Should().Be(2);
            consoleBuffer.GetRecent(serverId, 20).Should().Contain(x => x.Line.Contains("Retrying attempt 2", StringComparison.OrdinalIgnoreCase));
            var preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Single().UpdateState.Should().Be(WorkshopModUpdateState.Current);
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "ModUpdateFailed")).Should().BeFalse();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task StartUpdateEnabledModsAsync_records_operation_and_finishes_in_background_scope()
    {
        var root = CreateTempRoot();
        Directory.CreateDirectory(root);
        try
        {
            var dbPath = Path.Combine(root, "operations.db");
            var steamCmd = new RecordingSteamCmdService(null);
            var consoleBuffer = new ServerConsoleBuffer();
            var notifier = new RecordingRealtimeNotifier();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite($"Data Source={dbPath};Pooling=False"));
            services.AddSingleton<ISteamCmdService>(steamCmd);
            services.AddSingleton<ISteamCredentialStore>(new FixedSteamCredentialStore("steam-user", "steam-password", null));
            services.AddSingleton<IServerConsoleBuffer>(consoleBuffer);
            services.AddSingleton<IRealtimeNotifier>(notifier);
            services.AddSingleton<IWorkshopCollectionResolver>(new FixedWorkshopCollectionResolver());
            services.AddSingleton<IWorkshopFileMetadataResolver>(new FixedWorkshopFileMetadataResolver());
            services.AddSingleton<IOperationLockManager>(new OperationLockManager());
            services.AddSingleton<UpdateOperationCoordinator>();
            services.AddScoped<OperationTimelineService>();
            services.AddScoped<ApplicationSettingsService>();
            services.AddScoped<ServerModService>();
            using var provider = services.BuildServiceProvider();

            Guid serverId;
            Guid executionId;
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
                serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
                var service = scope.ServiceProvider.GetRequiredService<ServerModService>();
                await service.AddAsync(serverId, "123", "Mod One", null, isServerSide: false, isClientSide: true, CancellationToken.None);

                executionId = await service.StartUpdateEnabledModsAsync(serverId, "test-user", CancellationToken.None);
            }

            TaskExecution? execution = null;
            for (var i = 0; i < 60; i++)
            {
                await Task.Delay(50);
                using var scope = provider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                execution = await db.TaskExecutions
                    .Include(x => x.Stages)
                    .SingleAsync(x => x.Id == executionId);
                if (execution.State is not (TaskExecutionState.Queued or TaskExecutionState.Running))
                {
                    break;
                }
            }

            execution.Should().NotBeNull();
            execution!.State.Should().Be(TaskExecutionState.Succeeded);
            execution.ActionKind.Should().Be(ScheduledActionKind.UpdateMods);
            execution.Stages.Single(x => x.StageKind == OperationStageKind.WorkshopBatchUpdate).State.Should().Be(TaskExecutionState.Succeeded);
            execution.Stages.Single(x => x.StageKind == OperationStageKind.KeySync).State.Should().Be(TaskExecutionState.Succeeded);
            steamCmd.WorkshopDownloadCount.Should().Be(1);
            consoleBuffer.GetRecent(serverId, 10).Should().Contain(x => x.Line == "Workshop success");
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_prefers_cached_steam_login_after_session_is_validated()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var steamCmd = new RecordingSteamCmdService(null);
            var credentials = new FixedSteamCredentialStore("steam-user", "steam-password", null);
            await credentials.MarkSessionValidatedAsync("steam-user", server.SteamCmdDirectory, CancellationToken.None);
            var service = CreateModService(db, steamCmd, credentials);

            await service.AddAsync(serverId, "123", "Mod One", null, isServerSide: false, isClientSide: true, CancellationToken.None);
            await service.UpdateEnabledModsAsync(serverId, CancellationToken.None);

            steamCmd.LastWorkshopRequest.Should().NotBeNull();
            steamCmd.LastWorkshopRequest!.PreferCachedLogin.Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_syncs_enabled_bikey_files_into_server_keys_folder()
    {
        var root = CreateTempRoot();
        var modPath = Path.Combine(root, "mods", "@keys");
        Directory.CreateDirectory(Path.Combine(modPath, "keys"));
        await File.WriteAllTextAsync(Path.Combine(modPath, "keys", "test.bikey"), "key-data");
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            var service = CreateModService(db);

            await service.AddAsync(serverId, "456", "Key Mod", modPath, isServerSide: false, isClientSide: true, CancellationToken.None);

            var copied = await service.SyncKeysAsync(serverId, CancellationToken.None);

            copied.Should().Be(1);
            File.Exists(Path.Combine(server.InstallationDirectory, "keys", "test.bikey")).Should().BeTrue();
            (await db.ServerEvents.AnyAsync(x => x.GameServerId == serverId && x.EventType == "ModKeysSynced")).Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_syncs_keys_into_custom_keys_folder()
    {
        var root = CreateTempRoot();
        var modPath = Path.Combine(root, "mods", "@custom");
        var customKeysPath = Path.Combine(root, "shared-keys");
        Directory.CreateDirectory(Path.Combine(modPath, "keys"));
        await File.WriteAllTextAsync(Path.Combine(modPath, "keys", "custom.bikey"), "key-data");
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            server.CustomKeysDirectory = customKeysPath;
            server.ModKeySyncMode = ModKeySyncMode.Copy;
            await db.SaveChangesAsync();
            var service = CreateModService(db);

            await service.AddAsync(serverId, "456", "Key Mod", modPath, isServerSide: false, isClientSide: true, CancellationToken.None);

            var copied = await service.SyncKeysAsync(serverId, CancellationToken.None);

            copied.Should().Be(1);
            File.Exists(Path.Combine(customKeysPath, "custom.bikey")).Should().BeTrue();
            File.Exists(Path.Combine(server.InstallationDirectory, "keys", "custom.bikey")).Should().BeFalse();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_direct_folder_reference_counts_existing_keys_without_copying()
    {
        var root = CreateTempRoot();
        var modPath = Path.Combine(root, "mods", "@direct");
        var directKeysPath = Path.Combine(root, "direct-keys");
        Directory.CreateDirectory(Path.Combine(modPath, "keys"));
        Directory.CreateDirectory(directKeysPath);
        await File.WriteAllTextAsync(Path.Combine(modPath, "keys", "mod.bikey"), "mod-key-data");
        await File.WriteAllTextAsync(Path.Combine(directKeysPath, "direct.bikey"), "direct-key-data");
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.DayZ, ReleaseBranch.Stable, "DayZ local"), CancellationToken.None);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);
            server.CustomKeysDirectory = directKeysPath;
            server.ModKeySyncMode = ModKeySyncMode.DirectFolderReference;
            await db.SaveChangesAsync();
            var service = CreateModService(db);

            await service.AddAsync(serverId, "456", "Key Mod", modPath, isServerSide: false, isClientSide: true, CancellationToken.None);

            var referenced = await service.SyncKeysAsync(serverId, CancellationToken.None);

            referenced.Should().Be(1);
            File.Exists(Path.Combine(directKeysPath, "direct.bikey")).Should().BeTrue();
            File.Exists(Path.Combine(directKeysPath, "mod.bikey")).Should().BeFalse();
            File.Exists(Path.Combine(server.InstallationDirectory, "keys", "mod.bikey")).Should().BeFalse();
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ServerModService_adds_multiple_workshop_ids_and_imports_collection()
    {
        var root = CreateTempRoot();
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await using var db = await CreateDbAsync(connection);
            var provisioning = new ServerProvisioningService(db, new ServerCreateRequestValidator());
            var serverId = await provisioning.CreateAsync(CreateRequest(root, GameKind.Arma3, ReleaseBranch.Stable, "Arma local"), CancellationToken.None);
            var resolver = new FixedWorkshopCollectionResolver("3333", "4444", "2222");
            var service = CreateModService(db, collectionResolver: resolver);

            var bulkAdded = await service.AddManyAsync(serverId, "1111, 2222 https://steamcommunity.com/sharedfiles/filedetails/?id=1111", isServerSide: false, isClientSide: true, CancellationToken.None);
            var preview = await service.PreviewCollectionAsync(serverId, "https://steamcommunity.com/sharedfiles/filedetails/?id=9999", CancellationToken.None);
            var collectionAdded = await service.ImportCollectionAsync(serverId, "https://steamcommunity.com/sharedfiles/filedetails/?id=9999", isServerSide: true, isClientSide: false, CancellationToken.None);

            bulkAdded.Should().Be(2);
            preview.TotalItems.Should().Be(3);
            preview.NewItems.Should().Be(2);
            preview.DuplicateItems.Should().Be(1);
            preview.Items.Single(x => x.WorkshopId == "2222").IsAlreadyAssigned.Should().BeTrue();
            collectionAdded.Should().Be(2);
            resolver.LastCollection.Should().Be("https://steamcommunity.com/sharedfiles/filedetails/?id=9999");
            var preset = await service.GetAsync(serverId, CancellationToken.None);
            preset.Entries.Select(x => x.WorkshopId).Should().Equal("1111", "2222", "3333", "4444");
            preset.Entries.Single(x => x.WorkshopId == "3333").IsServerSide.Should().BeTrue();
        }
        finally
        {
            DeleteTempRoot(root);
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

    private static ServerCreateRequest CreateRequest(
        string root,
        GameKind gameKind,
        ReleaseBranch branch,
        string name,
        string? password = null,
        string? adminPassword = null,
        int port = 2302,
        int queryPort = 2303,
        int rconPort = 2304) =>
        new(
            gameKind,
            branch,
            name,
            Path.Combine(root, "server"),
            Path.Combine(root, "steamcmd"),
            "default",
            Path.Combine(root, "profile"),
            Path.Combine(root, "config"),
            port,
            queryPort,
            rconPort,
            password,
            adminPassword,
            32,
            null,
            null,
            true,
            true,
            "",
            new Dictionary<string, string>());

    private static ServerCommandService CreateCommandService(
        ApplicationDbContext db,
        IProcessManager processManager,
        ISteamCmdService? steamCmd = null,
        ISteamCredentialStore? credentials = null,
        IServerConsoleBuffer? consoleBuffer = null,
        IRealtimeNotifier? realtimeNotifier = null,
        UpdateOperationCoordinator? updateCoordinator = null)
    {
        var builder = new LaunchParameterBuilder();
        var providers = new IGameServerProvider[]
        {
            new Arma3ServerProvider(builder),
            new ArmaReforgerServerProvider(builder),
            new DayZServerProvider(builder),
            new DayZExperimentalServerProvider(builder)
        };

        return new ServerCommandService(
            db,
            processManager,
            steamCmd ?? new RecordingSteamCmdService(null),
            credentials ?? new FixedSteamCredentialStore("anonymous", null, null),
            new GameServerProviderRegistry(providers),
            new OperationLockManager(),
            new AuditWriter(db),
            consoleBuffer ?? new ServerConsoleBuffer(),
            realtimeNotifier ?? new NoopRealtimeNotifier(),
            updateCoordinator ?? new UpdateOperationCoordinator(),
            new OperationTimelineService(db),
            new ApplicationSettingsService(db));
    }

    private static ServerModService CreateModService(
        ApplicationDbContext db,
        ISteamCmdService? steamCmd = null,
        ISteamCredentialStore? credentials = null,
        IServerConsoleBuffer? consoleBuffer = null,
        IRealtimeNotifier? realtimeNotifier = null,
        IWorkshopCollectionResolver? collectionResolver = null,
        IOperationLockManager? locks = null,
        IReforgerWorkshopResolver? reforgerWorkshopResolver = null) =>
        new(
            db,
            steamCmd ?? new RecordingSteamCmdService(null),
            credentials ?? new FixedSteamCredentialStore("anonymous", null, null),
            consoleBuffer ?? new ServerConsoleBuffer(),
            realtimeNotifier ?? new NoopRealtimeNotifier(),
            collectionResolver ?? new FixedWorkshopCollectionResolver(),
            new FixedWorkshopFileMetadataResolver(),
            locks ?? new OperationLockManager(),
            new ApplicationSettingsService(db),
            reforgerWorkshopResolver ?? new FixedReforgerWorkshopResolver());

    private static string CreateTempRoot() =>
        Path.Combine(Path.GetTempPath(), "bsm-tests", Guid.NewGuid().ToString("N"));

    private static void DeleteTempRoot(string root)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }

                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(100);
            }
        }
    }

    private sealed class RecordingProcessManager : IProcessManager
    {
        public bool StartCalled { get; private set; }
        public ProcessSnapshot? Snapshot { get; init; }

        public Task<ProcessSnapshot> StartAsync(ProcessStartRequest request, CancellationToken cancellationToken)
        {
            StartCalled = true;
            return Task.FromResult(new ProcessSnapshot(4321, true, 0, 0, 1, DateTimeOffset.UtcNow, null));
        }

        public Task StopAsync(Guid serverId, TimeSpan gracefulTimeout, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task KillAsync(Guid serverId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<ProcessSnapshot?> GetSnapshotAsync(GameServer server, CancellationToken cancellationToken) => Task.FromResult(Snapshot);
    }

    private sealed class RecordingSteamCmdService(string? buildId) : ISteamCmdService
    {
        public SteamCmdOperationRequest? LastRequest { get; private set; }
        public int InstallAttemptCount { get; private set; }
        public bool EmitFailure { get; init; }
        public bool EmitSteamGuardPrompt { get; init; }
        public int TransientInstallFailuresRemaining { get; set; }
        public Action? OnInstallStarted { get; init; }

        public async IAsyncEnumerable<SteamCmdOutput> InstallOrUpdateAsync(SteamCmdOperationRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            LastRequest = request;
            InstallAttemptCount++;
            OnInstallStarted?.Invoke();
            await Task.Yield();
            if (EmitSteamGuardPrompt)
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "Steam Guard code required.", true);
            }

            if (TransientInstallFailuresRemaining > 0)
            {
                TransientInstallFailuresRemaining--;
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "connection timeout", true);
                yield break;
            }

            yield return EmitFailure
                ? new SteamCmdOutput(DateTimeOffset.UtcNow, "Error: update failed", true)
                : new SteamCmdOutput(DateTimeOffset.UtcNow, "Success", false);
        }

        public SteamCmdWorkshopBatchRequest? LastWorkshopRequest { get; private set; }
        public int WorkshopDownloadCount { get; private set; }
        public string? FailedWorkshopId { get; set; }
        public int TransientWorkshopFailuresRemaining { get; set; }

        public async IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemAsync(SteamCmdWorkshopRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var batchRequest = new SteamCmdWorkshopBatchRequest(
                request.ServerId,
                request.SteamCmdDirectory,
                request.WorkshopAppId,
                [request.WorkshopId],
                request.DownloadDirectory,
                request.LoginName,
                request.Password,
                request.SteamGuardCode,
                request.AdditionalArguments);

            await foreach (var output in DownloadWorkshopItemsAsync(batchRequest, cancellationToken))
            {
                yield return output;
            }
        }

        public async IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemsAsync(SteamCmdWorkshopBatchRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            LastWorkshopRequest = request;
            WorkshopDownloadCount++;
            await Task.Yield();
            if (TransientWorkshopFailuresRemaining > 0)
            {
                TransientWorkshopFailuresRemaining--;
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "connection timeout", true);
                yield break;
            }

            if (!string.IsNullOrWhiteSpace(FailedWorkshopId))
            {
                yield return new SteamCmdOutput(DateTimeOffset.UtcNow, $"ERROR! Download item {FailedWorkshopId} failed (Failure).", true);
            }

            foreach (var workshopId in request.WorkshopIds.Where(x => !string.Equals(x, FailedWorkshopId, StringComparison.Ordinal)))
            {
                Directory.CreateDirectory(Path.Combine(
                    request.DownloadDirectory,
                    "steamapps",
                    "workshop",
                    "content",
                    request.WorkshopAppId.ToString(),
                    workshopId));
            }

            yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "Workshop success", false);
        }

        public async IAsyncEnumerable<SteamCmdOutput> TestLoginAsync(SteamCmdLoginTestRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield return new SteamCmdOutput(DateTimeOffset.UtcNow, "SteamCMD login test completed.", false);
        }

        public Task EnsureInstalledAsync(string steamCmdDirectory, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string?> TryReadInstalledBuildIdAsync(string installationDirectory, int appId, CancellationToken cancellationToken) => Task.FromResult(buildId);
    }

    private sealed class FixedWorkshopCollectionResolver(params string[] ids) : IWorkshopCollectionResolver
    {
        public string? LastCollection { get; private set; }

        public Task<IReadOnlyList<string>> ResolveWorkshopIdsAsync(string collectionIdOrUrl, CancellationToken cancellationToken)
        {
            LastCollection = collectionIdOrUrl;
            return Task.FromResult<IReadOnlyList<string>>(ids);
        }
    }

    private sealed class FixedWorkshopFileMetadataResolver : IWorkshopFileMetadataResolver
    {
        public Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveAsync(
            IEnumerable<string> workshopIds,
            CancellationToken cancellationToken)
        {
            var metadata = workshopIds
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(
                    x => x,
                    x => new WorkshopFileMetadata(x, $"Resolved {x}", 1000, DateTimeOffset.UtcNow),
                    StringComparer.Ordinal);
            return Task.FromResult<IReadOnlyDictionary<string, WorkshopFileMetadata>>(metadata);
        }
    }

    private sealed class FixedReforgerWorkshopResolver : IReforgerWorkshopResolver
    {
        public Task<ReforgerWorkshopSearchModel> SearchAsync(
            string search,
            int page,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ReforgerWorkshopSearchModel(search, page, 0, []));

        public Task<IReadOnlyList<ReforgerWorkshopAssetModel>> ResolveWithDependenciesAsync(
            IEnumerable<string> addonIds,
            CancellationToken cancellationToken)
        {
            var assets = new List<ReforgerWorkshopAssetModel>();
            foreach (var id in addonIds.Select(x => x.ToUpperInvariant()).Distinct(StringComparer.Ordinal))
            {
                assets.Add(new ReforgerWorkshopAssetModel(
                    "1111111111111111",
                    "Dependency Addon",
                    "1.0.0",
                    100,
                    DateTimeOffset.UtcNow,
                    [],
                    []));
                assets.Add(new ReforgerWorkshopAssetModel(
                    id,
                    "BetterTracers",
                    "3.0.4",
                    200,
                    DateTimeOffset.UtcNow,
                    ["1111111111111111"],
                    [
                        new ReforgerScenarioPresetModel(
                            id,
                            "BetterTracers",
                            "{ABCDEF0123456789}Missions/Test.conf",
                            "Test Scenario",
                            "Game Master",
                            32)
                    ]));
            }

            return Task.FromResult<IReadOnlyList<ReforgerWorkshopAssetModel>>(assets.DistinctBy(x => x.AddonId).ToArray());
        }

        public Task<IReadOnlyList<ReforgerScenarioPresetModel>> ResolveScenariosAsync(
            string addonId,
            CancellationToken cancellationToken)
        {
            if (!string.Equals(addonId, "59673B6FBB95459F", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<IReadOnlyList<ReforgerScenarioPresetModel>>([]);
            }

            return Task.FromResult<IReadOnlyList<ReforgerScenarioPresetModel>>(
            [
                new ReforgerScenarioPresetModel(
                    addonId.ToUpperInvariant(),
                    "BetterTracers",
                    "{ABCDEF0123456789}Missions/Test.conf",
                    "Test Scenario",
                    "Game Master",
                    32)
            ]);
        }
    }

    private sealed class FixedSteamCredentialStore(string loginName, string? password, string? steamGuardCode) : ISteamCredentialStore
    {
        private SteamSessionStatus _sessionStatus = new(loginName, null, null);

        public Task<SteamCredentials> GetAsync(CancellationToken cancellationToken) => Task.FromResult(new SteamCredentials(loginName, password));
        public Task SetAsync(string loginName, string? password, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetSteamGuardCodeAsync(string? code, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string?> ConsumeSteamGuardCodeAsync(CancellationToken cancellationToken) => Task.FromResult(steamGuardCode);
        public Task<SteamSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken) => Task.FromResult(_sessionStatus);
        public Task MarkSessionValidatedAsync(string loginName, string steamCmdDirectory, CancellationToken cancellationToken)
        {
            _sessionStatus = new SteamSessionStatus(loginName, Path.GetFullPath(steamCmdDirectory), DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }

        public Task InvalidateSessionAsync(CancellationToken cancellationToken)
        {
            _sessionStatus = new SteamSessionStatus(loginName, null, null);
            return Task.CompletedTask;
        }
    }

    private sealed class NoopRealtimeNotifier : IRealtimeNotifier
    {
        public Task ServerChangedAsync(Guid serverId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DashboardChangedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConsoleLineAsync(Guid serverId, SteamCmdOutput output, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public List<SteamCmdOutput> ConsoleLines { get; } = [];

        public Task ServerChangedAsync(Guid serverId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DashboardChangedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ConsoleLineAsync(Guid serverId, SteamCmdOutput output, CancellationToken cancellationToken)
        {
            ConsoleLines.Add(output);
            return Task.CompletedTask;
        }
    }
}
