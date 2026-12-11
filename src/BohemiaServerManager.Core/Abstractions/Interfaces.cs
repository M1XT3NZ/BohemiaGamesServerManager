using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Core.Abstractions;

public interface IGameServerProvider
{
    GameKind GameKind { get; }
    bool Supports(GameDefinition definition);
    string GetExecutableName(GameDefinition definition, bool windows);
    IReadOnlyList<string> BuildArguments(GameServer server, IReadOnlyList<LaunchParameter> parameters);
    string BuildCommandPreview(GameServer server, IReadOnlyList<LaunchParameter> parameters, bool windows);
    string? GetBetaBranch(GameDefinition definition);
}

public interface IGameServerProviderRegistry
{
    IGameServerProvider GetProvider(GameKind gameKind);
}

public interface ILaunchParameterBuilder
{
    IReadOnlyList<string> BuildArguments(GameServer server, IReadOnlyList<LaunchParameter> parameters);
    string BuildPreview(string executablePath, IReadOnlyList<string> arguments, bool windows);
}

public interface IProcessManager
{
    Task<ProcessSnapshot> StartAsync(ProcessStartRequest request, CancellationToken cancellationToken);
    Task StopAsync(Guid serverId, TimeSpan gracefulTimeout, CancellationToken cancellationToken);
    Task KillAsync(Guid serverId, CancellationToken cancellationToken);
    Task<ProcessSnapshot?> GetSnapshotAsync(GameServer server, CancellationToken cancellationToken);
}

public interface ISteamCmdService
{
    IAsyncEnumerable<SteamCmdOutput> InstallOrUpdateAsync(SteamCmdOperationRequest request, CancellationToken cancellationToken);
    IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemAsync(SteamCmdWorkshopRequest request, CancellationToken cancellationToken);
    IAsyncEnumerable<SteamCmdOutput> DownloadWorkshopItemsAsync(SteamCmdWorkshopBatchRequest request, CancellationToken cancellationToken);
    IAsyncEnumerable<SteamCmdOutput> TestLoginAsync(SteamCmdLoginTestRequest request, CancellationToken cancellationToken);
    Task EnsureInstalledAsync(string steamCmdDirectory, CancellationToken cancellationToken);
    Task<string?> TryReadInstalledBuildIdAsync(string installationDirectory, int appId, CancellationToken cancellationToken);
}

public sealed record SteamCredentials(string LoginName, string? Password);

public interface ISteamCredentialStore
{
    Task<SteamCredentials> GetAsync(CancellationToken cancellationToken);
    Task SetAsync(string loginName, string? password, CancellationToken cancellationToken);
    Task SetSteamGuardCodeAsync(string? code, CancellationToken cancellationToken);
    Task<string?> ConsumeSteamGuardCodeAsync(CancellationToken cancellationToken);
    Task<SteamSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken);
    Task MarkSessionValidatedAsync(string loginName, string steamCmdDirectory, CancellationToken cancellationToken);
    Task InvalidateSessionAsync(CancellationToken cancellationToken);
    Task<string?> GetWebApiKeyAsync(CancellationToken cancellationToken);
    Task SetWebApiKeyAsync(string? webApiKey, CancellationToken cancellationToken);
}

public interface ISteamWorkshopBrowser
{
    Task<SteamWorkshopSearchModel> SearchAsync(
        int workshopAppId,
        string search,
        SteamWorkshopSort sort,
        int page,
        CancellationToken cancellationToken);
}

public interface IWorkshopCollectionResolver
{
    Task<IReadOnlyList<string>> ResolveWorkshopIdsAsync(string collectionIdOrUrl, CancellationToken cancellationToken);
}

public interface IWorkshopFileMetadataResolver
{
    Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveAsync(
        IEnumerable<string> workshopIds,
        CancellationToken cancellationToken);
}

public interface IReforgerWorkshopResolver
{
    Task<ReforgerWorkshopSearchModel> SearchAsync(
        string search,
        int page,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ReforgerWorkshopAssetModel>> ResolveWithDependenciesAsync(
        IEnumerable<string> addonIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ReforgerScenarioPresetModel>> ResolveScenariosAsync(
        string addonId,
        CancellationToken cancellationToken);
}

public interface IServerCommandService
{
    Task StartAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
    Task StopAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
    Task RestartAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
    Task UpdateAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
    Task<bool> CancelUpdateAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
    Task DeleteAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
    Task ReconcileStateAsync(Guid serverId, string? userId, CancellationToken cancellationToken);
}

public interface IDashboardService
{
    Task<DashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken);
}

public interface IServerQueryService
{
    Task<ServerQueryResult> QueryAsync(GameServer server, CancellationToken cancellationToken);
}

public interface IServerConsoleBuffer
{
    void Append(Guid serverId, string line, bool isError);
    IReadOnlyList<SteamCmdOutput> GetRecent(Guid serverId, int count);
    IDisposable Subscribe(Guid serverId, Action<SteamCmdOutput> handler);
}

public interface ISteamCmdConsoleBuffer
{
    void Append(Guid serverId, string line, bool isError);
    IReadOnlyList<SteamCmdOutput> GetRecent(Guid serverId, int count);
    IDisposable Subscribe(Guid serverId, Action<SteamCmdOutput> handler);
}

public interface IRealtimeNotifier
{
    Task ServerChangedAsync(Guid serverId, CancellationToken cancellationToken);
    Task DashboardChangedAsync(CancellationToken cancellationToken);
    Task ConsoleLineAsync(Guid serverId, SteamCmdOutput output, CancellationToken cancellationToken);
    IDisposable SubscribeServerChanged(Guid serverId, Action<Guid> handler) => EmptySubscription.Instance;
    IDisposable SubscribeDashboardChanged(Action handler) => EmptySubscription.Instance;
}

public sealed class EmptySubscription : IDisposable
{
    public static EmptySubscription Instance { get; } = new();
    public void Dispose()
    {
    }
}

public interface IPathSecurityService
{
    bool IsPathInsideRoot(string rootPath, string candidatePath);
    string GetFullPath(string path);
}

public interface IOperationLockManager
{
    Task<IDisposable> AcquireServerLockAsync(Guid serverId, string operationName, CancellationToken cancellationToken);
}

public interface IAuditWriter
{
    Task WriteAsync(string? userId, string action, string target, string result, CancellationToken cancellationToken);
}
