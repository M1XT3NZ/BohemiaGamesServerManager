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
}
