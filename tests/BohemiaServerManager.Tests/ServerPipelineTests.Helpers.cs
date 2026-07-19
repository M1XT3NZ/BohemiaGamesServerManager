using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Providers;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Tests;

public sealed partial class ServerPipelineTests
{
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
