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
}
