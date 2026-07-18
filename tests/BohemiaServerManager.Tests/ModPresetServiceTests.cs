using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed class ModPresetServiceTests
{
    [Fact]
    public async Task AddManyAsync_uses_workshop_metadata_title()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("843425103", "CBA_A3")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.Arma3Definition, "Main Preset", CancellationToken.None);

        await service.AddManyAsync(presetId, "843425103", isServerSide: false, isClientSide: true, CancellationToken.None);

        var detail = await service.GetAsync(presetId, CancellationToken.None);
        detail.Entries.Should().ContainSingle();
        detail.Entries[0].Title.Should().Be("CBA_A3");
        detail.Entries[0].WorkshopId.Should().Be("843425103");
    }

    [Fact]
    public async Task CheckForUpdatesAsync_marks_downloaded_mod_when_remote_timestamp_is_newer()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var remoteUpdatedAt = DateTimeOffset.UtcNow;
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("843425103", "CBA_A3", remoteUpdatedAt)),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.Arma3Definition, "Main Preset", CancellationToken.None);
        await service.AddManyAsync(presetId, "843425103", isServerSide: false, isClientSide: true, CancellationToken.None);
        var mod = await db.WorkshopMods.SingleAsync(x => x.WorkshopId == "843425103");
        var localPath = Path.Combine(Path.GetTempPath(), "bsm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(localPath);
        try
        {
            mod.LocalPath = localPath;
            mod.LastUpdatedAt = remoteUpdatedAt.AddDays(-1);
            await db.SaveChangesAsync();

            await service.CheckForUpdatesAsync(presetId, CancellationToken.None);

            var detail = await service.GetAsync(presetId, CancellationToken.None);
            detail.Entries.Should().ContainSingle(x => x.UpdateState == WorkshopModUpdateState.UpdateAvailable);
        }
        finally
        {
            if (Directory.Exists(localPath))
            {
                Directory.Delete(localPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DuplicateAndAssignAsync_copy_entries_and_assign_to_selected_servers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var host = new ManagedHost
        {
            Id = KnownIds.LocalHost,
            Name = "Local",
            MachineName = "local",
            IsLocal = true,
            IsOnline = true
        };
        var server = new GameServer
        {
            ManagedHostId = host.Id,
            GameDefinitionId = KnownIds.Arma3Definition,
            Name = "Server 1",
            ProfileName = "default",
            InstallationDirectory = "server",
            SteamCmdDirectory = "steamcmd",
            ProfileDirectory = "profile",
            ConfigurationDirectory = "config",
            ConfigurationFileName = "server.cfg",
            Port = 2302,
            QueryPort = 2303,
            RconPort = 2304
        };
        db.ManagedHosts.Add(host);
        db.GameServers.Add(server);
        await db.SaveChangesAsync();

        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("843425103", "CBA_A3")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.Arma3Definition, "Main Preset", CancellationToken.None);
        await service.AddManyAsync(presetId, "843425103", isServerSide: false, isClientSide: true, CancellationToken.None);

        var copyId = await service.DuplicateAsync(presetId, "Copied Preset", CancellationToken.None);
        await service.AssignAsync(copyId, [server.Id], CancellationToken.None);

        var copy = await service.GetAsync(copyId, CancellationToken.None);
        copy.Name.Should().Be("Copied Preset");
        copy.Entries.Should().ContainSingle(x => x.Title == "CBA_A3");
        copy.Servers.Should().ContainSingle(x => x.ServerId == server.Id && x.IsAssigned);
    }

    [Fact]
    public async Task ExportJsonAsync_and_ImportJsonAsync_round_trip_preset_entries()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("843425103", "CBA_A3")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.Arma3Definition, "Exported Preset", CancellationToken.None);
        await service.AddManyAsync(presetId, "843425103", isServerSide: false, isClientSide: true, CancellationToken.None, isHeadlessClientSide: true);

        var json = await service.ExportJsonAsync(presetId, CancellationToken.None);
        var result = await service.ImportJsonAsync(json, "Imported Preset", CancellationToken.None);

        var imported = await service.GetAsync(result.PresetId, CancellationToken.None);
        imported.Name.Should().Be("Imported Preset");
        imported.Entries.Should().ContainSingle(x => x.WorkshopId == "843425103" && x.Title == "CBA_A3" && x.IsHeadlessClientSide);
    }

    [Fact]
    public async Task ImportArma3LauncherPresetAsync_imports_official_launcher_html()
    {
        const string html = """
            <?xml version="1.0" encoding="utf-8"?>
            <html>
              <head>
                <meta name="arma:Type" content="preset" />
                <meta name="arma:PresetName" content="test" />
              </head>
              <body>
                <div class="mod-list">
                  <table>
                    <tr data-type="ModContainer">
                      <td data-type="DisplayName">RHSUSAF</td>
                      <td><span class="from-steam">Steam</span></td>
                      <td><a href="https://steamcommunity.com/sharedfiles/filedetails/?id=843577117" data-type="Link">link</a></td>
                    </tr>
                    <tr data-type="ModContainer">
                      <td data-type="DisplayName">RHSAFRF</td>
                      <td><span class="from-steam">Steam</span></td>
                      <td><a href="https://steamcommunity.com/sharedfiles/filedetails/?id=843425103" data-type="Link">link</a></td>
                    </tr>
                  </table>
                </div>
              </body>
            </html>
            """;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(
                ("843577117", "Resolved RHSUSAF"),
                ("843425103", "Resolved RHSAFRF")),
            new FixedWorkshopCollectionResolver());

        var result = await service.ImportArma3LauncherPresetAsync(html, null, CancellationToken.None);

        result.PresetName.Should().Be("test");
        result.ImportedMods.Should().Be(2);
        var imported = await service.GetAsync(result.PresetId, CancellationToken.None);
        imported.GameDefinitionId.Should().Be(KnownIds.Arma3Definition);
        imported.Entries.Select(x => x.WorkshopId).Should().Equal("843577117", "843425103");
        imported.Entries.Select(x => x.Title).Should().Equal("RHSUSAF", "RHSAFRF");
    }

    [Fact]
    public async Task ExportArma3LauncherHtmlAsync_exports_importable_launcher_html()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(
                ("843425103", "CBA_A3"),
                ("450814997", "ACE <Medical>")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.Arma3Definition, "Exported & Ready", CancellationToken.None);
        await service.AddManyAsync(presetId, "843425103 450814997", isServerSide: false, isClientSide: true, CancellationToken.None);

        var html = await service.ExportArma3LauncherHtmlAsync(presetId, CancellationToken.None);
        var imported = await service.ImportArma3LauncherPresetAsync(html, "Roundtrip", CancellationToken.None);

        html.Should().Contain("arma:Type");
        html.Should().Contain("arma:PresetName");
        html.Should().Contain("ModContainer");
        html.Should().Contain("https://steamcommunity.com/sharedfiles/filedetails/?id=843425103");
        html.Should().Contain("ACE &lt;Medical&gt;");
        var detail = await service.GetAsync(imported.PresetId, CancellationToken.None);
        detail.Entries.Select(x => x.WorkshopId).Should().Equal("843425103", "450814997");
        detail.Entries.Select(x => x.Title).Should().Equal("CBA_A3", "ACE <Medical>");
    }

    [Fact]
    public async Task ExportArma3LauncherHtmlAsync_rejects_non_arma3_presets()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("1559212036", "CF")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.DayZDefinition, "DayZ Preset", CancellationToken.None);
        await service.AddManyAsync(presetId, "1559212036", isServerSide: false, isClientSide: true, CancellationToken.None);

        var act = () => service.ExportArma3LauncherHtmlAsync(presetId, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*only available for Arma 3*");
    }

    [Fact]
    public async Task GetAsync_keeps_dayz_stable_and_experimental_assignments_separate()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var stableServer = await CreateServerAsync(db, KnownIds.DayZDefinition, "DayZ Stable", 2302);
        var experimentalServer = await CreateServerAsync(db, KnownIds.DayZExperimentalDefinition, "DayZ Experimental", 2402);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("1559212036", "CF")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.DayZDefinition, "Stable DayZ Preset", CancellationToken.None);

        var detail = await service.GetAsync(presetId, CancellationToken.None);

        detail.GameName.Should().Contain("Workshop app 221100");
        detail.Servers.Should().ContainSingle(x => x.ServerId == stableServer.Id);
        detail.Servers.Should().NotContain(x => x.ServerId == experimentalServer.Id);
    }

    [Fact]
    public async Task AssignAsync_rejects_dayz_preset_assignment_to_experimental_server()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var experimentalServer = await CreateServerAsync(db, KnownIds.DayZExperimentalDefinition, "DayZ Experimental", 2402);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(("1559212036", "CF")),
            new FixedWorkshopCollectionResolver());
        var presetId = await service.CreateAsync(KnownIds.DayZDefinition, "Stable DayZ Preset", CancellationToken.None);

        var act = () => service.AssignAsync(presetId, [experimentalServer.Id], CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*same game branch and Steam Workshop app*");
    }

    [Fact]
    public async Task AddManyAsync_accepts_reforger_addon_ids_and_rejects_collection_import()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var service = new ModPresetService(
            db,
            new FixedWorkshopFileMetadataResolver(Array.Empty<(string Id, string Title)>()),
            new FixedWorkshopCollectionResolver("123456"),
            new FixedReforgerWorkshopResolver());
        var presetId = await service.CreateAsync(KnownIds.ArmaReforgerDefinition, "Reforger Addons", CancellationToken.None);

        var added = await service.AddManyAsync(
            presetId,
            "https://reforger.armaplatform.com/workshop/59673b6fbb95459f",
            isServerSide: false,
            isClientSide: true,
            CancellationToken.None);
        var importCollection = () => service.ImportCollectionAsync(presetId, "123456", false, true, CancellationToken.None);

        added.Should().Be(2);
        var detail = await service.GetAsync(presetId, CancellationToken.None);
        detail.Entries.Select(x => x.WorkshopId).Should().Equal("1111111111111111", "59673B6FBB95459F");
        var rootMod = await db.WorkshopMods.SingleAsync(x => x.WorkshopId == "59673B6FBB95459F");
        rootMod.Title.Should().Be("BetterTracers");
        rootMod.RemoteVersion.Should().Be("3.0.4");
        await importCollection.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*collection import is not supported for Reforger presets*");
    }

    [Fact]
    public async Task ServerModService_uses_workshop_metadata_title_when_title_is_empty()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDbAsync(connection);
        var server = await CreateServerAsync(db);
        var service = new ServerModService(
            db,
            new UnusedSteamCmdService(),
            new FixedSteamCredentialStore(),
            new ServerConsoleBuffer(),
            new NoopRealtimeNotifier(),
            new FixedWorkshopCollectionResolver(),
            new FixedWorkshopFileMetadataResolver(("843425103", "CBA_A3")),
            new OperationLockManager(),
            new ApplicationSettingsService(db));

        await service.AddAsync(server.Id, "843425103", title: null, localPath: null, isServerSide: false, isClientSide: true, CancellationToken.None);

        var preset = await service.GetAsync(server.Id, CancellationToken.None);
        preset.Entries.Should().ContainSingle(x => x.Title == "CBA_A3");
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

    private static async Task<GameServer> CreateServerAsync(
        ApplicationDbContext db,
        Guid? gameDefinitionId = null,
        string name = "Server 1",
        int port = 2302)
    {
        if (!await db.ManagedHosts.AnyAsync(x => x.Id == KnownIds.LocalHost))
        {
            db.ManagedHosts.Add(new ManagedHost
            {
                Id = KnownIds.LocalHost,
                Name = "Local",
                MachineName = "local",
                IsLocal = true,
                IsOnline = true
            });
        }

        var server = new GameServer
        {
            ManagedHostId = KnownIds.LocalHost,
            GameDefinitionId = gameDefinitionId ?? KnownIds.Arma3Definition,
            Name = name,
            ProfileName = "default",
            InstallationDirectory = name,
            SteamCmdDirectory = Path.Combine(name, "steamcmd"),
            ProfileDirectory = Path.Combine(name, "profile"),
            ConfigurationDirectory = Path.Combine(name, "config"),
            ConfigurationFileName = "server.cfg",
            Port = port,
            QueryPort = port + 1,
            RconPort = port + 2
        };
        db.GameServers.Add(server);
        await db.SaveChangesAsync();
        return server;
    }

    private sealed class FixedWorkshopFileMetadataResolver(params (string Id, string Title, DateTimeOffset? UpdatedAt)[] items) : IWorkshopFileMetadataResolver
    {
        public FixedWorkshopFileMetadataResolver(params (string Id, string Title)[] items)
            : this(items.Select(x => (x.Id, x.Title, (DateTimeOffset?)DateTimeOffset.UtcNow)).ToArray())
        {
        }

        public Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveAsync(
            IEnumerable<string> workshopIds,
            CancellationToken cancellationToken)
        {
            var configured = items.ToDictionary(x => x.Id, x => x, StringComparer.Ordinal);
            var metadata = workshopIds
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(
                    x => x,
                    x => configured.TryGetValue(x, out var item)
                        ? new WorkshopFileMetadata(x, item.Title, 1000, item.UpdatedAt)
                        : new WorkshopFileMetadata(x, $"Resolved {x}", 1000, DateTimeOffset.UtcNow),
                    StringComparer.Ordinal);
            return Task.FromResult<IReadOnlyDictionary<string, WorkshopFileMetadata>>(metadata);
        }
    }

    private sealed class FixedWorkshopCollectionResolver(params string[] ids) : IWorkshopCollectionResolver
    {
        public Task<IReadOnlyList<string>> ResolveWorkshopIdsAsync(string collectionIdOrUrl, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(ids);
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
            foreach (var id in addonIds.Select(x => x.ToUpperInvariant()))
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
                    []));
            }

            return Task.FromResult<IReadOnlyList<ReforgerWorkshopAssetModel>>(assets.DistinctBy(x => x.AddonId).ToArray());
        }

        public Task<IReadOnlyList<ReforgerScenarioPresetModel>> ResolveScenariosAsync(
            string addonId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReforgerScenarioPresetModel>>([]);
    }

    private sealed class FixedSteamCredentialStore : ISteamCredentialStore
    {
        public Task<SteamCredentials> GetAsync(CancellationToken cancellationToken) => Task.FromResult(new SteamCredentials("anonymous", null));
        public Task SetAsync(string loginName, string? password, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetSteamGuardCodeAsync(string? code, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string?> ConsumeSteamGuardCodeAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public Task<SteamSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken) => Task.FromResult(new SteamSessionStatus("anonymous", null, null));
        public Task MarkSessionValidatedAsync(string loginName, string steamCmdDirectory, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task InvalidateSessionAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoopRealtimeNotifier : IRealtimeNotifier
    {
        public Task ServerChangedAsync(Guid serverId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DashboardChangedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConsoleLineAsync(Guid serverId, SteamCmdOutput output, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class UnusedSteamCmdService : ISteamCmdService
    {
        public async IAsyncEnumerable<SteamCmdOutput> InstallOrUpdateAsync(SteamCmdOperationRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemAsync(SteamCmdWorkshopRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemsAsync(SteamCmdWorkshopBatchRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<SteamCmdOutput> TestLoginAsync(SteamCmdLoginTestRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task EnsureInstalledAsync(string steamCmdDirectory, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string?> TryReadInstalledBuildIdAsync(string installationDirectory, int appId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}
