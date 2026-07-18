using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerModService(
    ApplicationDbContext dbContext,
    ISteamCmdService steamCmdService,
    ISteamCredentialStore steamCredentialStore,
    IServerConsoleBuffer consoleBuffer,
    IRealtimeNotifier realtimeNotifier,
    IWorkshopCollectionResolver collectionResolver,
    IWorkshopFileMetadataResolver metadataResolver,
    IOperationLockManager locks,
    ApplicationSettingsService applicationSettings,
    IReforgerWorkshopResolver? reforgerWorkshopResolver = null,
    IServiceScopeFactory? scopeFactory = null,
    UpdateOperationCoordinator? updateCoordinator = null,
    OperationTimelineService? operationTimeline = null)
{
    public async Task<ServerModPresetModel> GetAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        await dbContext.Entry(preset)
            .Collection(x => x.Entries)
            .Query()
            .Include(x => x.WorkshopMod)
            .LoadAsync(cancellationToken);

        var updateEvents = await GetModUpdateEventsAsync(serverId, cancellationToken);
        return new ServerModPresetModel(
            preset.Id,
            preset.Name,
            preset.Entries
                .OrderBy(x => x.SortOrder)
                .Select(x => ToModel(x, updateEvents))
                .ToArray());
    }

    public async Task AddAsync(
        Guid serverId,
        string workshopId,
        string? title,
        string? localPath,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken,
        bool isHeadlessClientSide = false)
    {
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        var usesReforgerAddons = server.GameDefinition?.UsesReforgerAddons == true;
        workshopId = NormalizeWorkshopId(workshopId, usesReforgerAddons);
        var metadata = usesReforgerAddons
            ? await ResolveReforgerMetadataAsync([workshopId], cancellationToken)
            : await ResolveMetadataAsync([workshopId], cancellationToken);
        foreach (var id in usesReforgerAddons && metadata.Count > 0 ? metadata.Keys : [workshopId])
        {
            await AddWorkshopIdAsync(serverId, id, title: id == workshopId ? title : null, localPath, isServerSide, isClientSide, isHeadlessClientSide, metadata, cancellationToken);
        }
    }

    public async Task<int> AddManyAsync(
        Guid serverId,
        string workshopIds,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken,
        bool isHeadlessClientSide = false)
    {
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        var usesReforgerAddons = server.GameDefinition?.UsesReforgerAddons == true;
        var ids = ExtractWorkshopIds(workshopIds, usesReforgerAddons);
        if (ids.Count == 0)
        {
            throw new InvalidOperationException(usesReforgerAddons
                ? "Enter at least one 16-character Reforger add-on ID."
                : "Enter at least one numeric Workshop ID.");
        }

        var metadata = usesReforgerAddons
            ? await ResolveReforgerMetadataAsync(ids, cancellationToken)
            : await ResolveMetadataAsync(ids, cancellationToken);
        var added = 0;
        foreach (var id in usesReforgerAddons && metadata.Count > 0 ? metadata.Keys : ids)
        {
            if (await AddWorkshopIdAsync(serverId, id, null, null, isServerSide, isClientSide, isHeadlessClientSide, metadata, cancellationToken))
            {
                added++;
            }
        }

        return added;
    }

    public async Task<int> ImportCollectionAsync(
        Guid serverId,
        string collectionIdOrUrl,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken,
        bool isHeadlessClientSide = false)
    {
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        if (server.GameDefinition?.UsesReforgerAddons == true)
        {
            throw new InvalidOperationException("Reforger add-ons use 16-character add-on IDs; Steam Workshop collection import is not supported for Reforger servers.");
        }

        var ids = await collectionResolver.ResolveWorkshopIdsAsync(collectionIdOrUrl, cancellationToken);
        if (ids.Count == 0)
        {
            throw new InvalidOperationException("No Workshop items were found in that collection.");
        }

        var metadata = await ResolveMetadataAsync(ids, cancellationToken);
        var added = 0;
        foreach (var id in ids)
        {
            if (await AddWorkshopIdAsync(serverId, id, null, null, isServerSide, isClientSide, isHeadlessClientSide, metadata, cancellationToken))
            {
                added++;
            }
        }

        return added;
    }

    public async Task<WorkshopCollectionPreviewModel> PreviewCollectionAsync(
        Guid serverId,
        string collectionIdOrUrl,
        CancellationToken cancellationToken)
    {
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        if (server.GameDefinition?.UsesReforgerAddons == true)
        {
            throw new InvalidOperationException("Reforger add-ons use 16-character add-on IDs; Steam Workshop collection preview is not supported for Reforger servers.");
        }

        var ids = await collectionResolver.ResolveWorkshopIdsAsync(collectionIdOrUrl, cancellationToken);
        if (ids.Count == 0)
        {
            throw new InvalidOperationException("No Workshop items were found in that collection.");
        }

        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        await dbContext.Entry(preset)
            .Collection(x => x.Entries)
            .Query()
            .Include(x => x.WorkshopMod)
            .LoadAsync(cancellationToken);

        var assignedIds = preset.Entries
            .Select(x => x.WorkshopMod?.WorkshopId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToHashSet(StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var items = ids.Select((id, index) =>
        {
            var duplicateInCollection = !seenIds.Add(id);
            return new WorkshopCollectionPreviewItemModel(
                index + 1,
                id,
                assignedIds.Contains(id),
                duplicateInCollection);
        }).ToArray();

        var duplicateItems = items.Count(x => x.IsAlreadyAssigned || x.IsDuplicateInCollection);
        return new WorkshopCollectionPreviewModel(
            collectionIdOrUrl,
            items.Length,
            items.Length - duplicateItems,
            duplicateItems,
            items);
    }

    private async Task<bool> AddWorkshopIdAsync(
        Guid serverId,
        string workshopId,
        string? title,
        string? localPath,
        bool isServerSide,
        bool isClientSide,
        bool isHeadlessClientSide,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata,
        CancellationToken cancellationToken)
    {
        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        workshopId = NormalizeWorkshopId(workshopId, server.GameDefinition?.UsesReforgerAddons == true);
        var mod = await dbContext.WorkshopMods.FirstOrDefaultAsync(
            x => x.GameDefinitionId == server.GameDefinitionId && x.WorkshopId == workshopId,
            cancellationToken);
        var resolvedTitle = ResolveTitle(workshopId, title, metadata);
        var resolvedSize = ResolveSize(workshopId, metadata);
        var resolvedRemoteUpdatedAt = ResolveRemoteUpdatedAt(workshopId, metadata);

        if (mod is null)
        {
            mod = new WorkshopMod
            {
                GameDefinitionId = server.GameDefinitionId,
                WorkshopId = workshopId,
                Title = resolvedTitle,
                LocalPath = string.IsNullOrWhiteSpace(localPath) ? "" : Path.GetFullPath(localPath),
                InstalledSizeBytes = resolvedSize ?? 0,
                RemoteUpdatedAt = resolvedRemoteUpdatedAt,
                RemoteVersion = ResolveVersion(workshopId, metadata),
                IsServerSide = isServerSide,
                IsClientSide = isClientSide
            };
            dbContext.WorkshopMods.Add(mod);
        }
        else
        {
            if (ShouldReplaceTitle(mod.Title, workshopId, title))
            {
                mod.Title = resolvedTitle;
            }

            mod.LocalPath = string.IsNullOrWhiteSpace(localPath) ? mod.LocalPath : Path.GetFullPath(localPath);
            mod.InstalledSizeBytes = resolvedSize ?? mod.InstalledSizeBytes;
            mod.RemoteUpdatedAt = resolvedRemoteUpdatedAt ?? mod.RemoteUpdatedAt;
            mod.RemoteVersion = ResolveVersion(workshopId, metadata) ?? mod.RemoteVersion;
            mod.IsServerSide = isServerSide;
            mod.IsClientSide = isClientSide;
        }

        var exists = await dbContext.ModPresetEntries.AnyAsync(
            x => x.ModPresetId == preset.Id && x.WorkshopModId == mod.Id,
            cancellationToken);
        if (exists)
        {
            return false;
        }

        var nextSort = await dbContext.ModPresetEntries
            .Where(x => x.ModPresetId == preset.Id)
            .Select(x => (int?)x.SortOrder)
            .MaxAsync(cancellationToken) ?? 0;

        dbContext.ModPresetEntries.Add(new ModPresetEntry
        {
            ModPresetId = preset.Id,
            WorkshopModId = mod.Id,
            SortOrder = nextSort + 10,
            IsEnabled = true,
            IsServerSide = isServerSide,
            IsHeadlessClientSide = isHeadlessClientSide
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<int> CheckForUpdatesAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        var entries = await dbContext.ModPresetEntries
            .Include(x => x.WorkshopMod)
            .Where(x => x.ModPresetId == preset.Id)
            .OrderBy(x => x.SortOrder)
            .ToListAsync(cancellationToken);

        if (server.GameDefinition?.UsesReforgerAddons == true)
        {
            var metadata = await ResolveReforgerMetadataAsync(
                entries
                    .Select(x => x.WorkshopMod?.WorkshopId)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Cast<string>()
                    .ToArray(),
                cancellationToken);
            var changed = ApplyMetadata(
                entries.Select(x => x.WorkshopMod).Where(x => x is not null).Cast<WorkshopMod>().ToArray(),
                metadata);
            await dbContext.SaveChangesAsync(cancellationToken);
            return changed;
        }

        return await RefreshMetadataAsync(entries.Select(x => x.WorkshopMod).Where(x => x is not null).Cast<WorkshopMod>().ToArray(), cancellationToken);
    }

    public async Task ToggleAsync(Guid entryId, bool enabled, CancellationToken cancellationToken)
    {
        var entry = await dbContext.ModPresetEntries.FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");
        entry.IsEnabled = enabled;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var entry = await dbContext.ModPresetEntries.FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");
        dbContext.ModPresetEntries.Remove(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<Guid> StartUpdateModAsync(Guid serverId, Guid entryId, string? userId, CancellationToken cancellationToken) =>
        StartQueuedModUpdateAsync(serverId, entryId, retryFailedOnly: false, userId, cancellationToken);

    public Task<Guid> StartUpdateEnabledModsAsync(Guid serverId, string? userId, CancellationToken cancellationToken) =>
        StartQueuedModUpdateAsync(serverId, entryId: null, retryFailedOnly: false, userId, cancellationToken);

    public Task<Guid> StartUpdateFailedModsAsync(Guid serverId, string? userId, CancellationToken cancellationToken) =>
        StartQueuedModUpdateAsync(serverId, entryId: null, retryFailedOnly: true, userId, cancellationToken);

    public async Task UpdateModAsync(Guid serverId, Guid entryId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "update-mod", cancellationToken);
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        ThrowIfReforgerAddons(server);
        var entry = await dbContext.ModPresetEntries
            .Include(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");

        await DownloadAndUpdateEntriesAsync(server, [entry], cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateEnabledModsAsync(Guid serverId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "update-mods", cancellationToken);
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        ThrowIfReforgerAddons(server);
        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        var entries = await dbContext.ModPresetEntries
            .Include(x => x.WorkshopMod)
            .Where(x => x.ModPresetId == preset.Id && x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ToListAsync(cancellationToken);

        await DownloadAndUpdateEntriesAsync(server, entries, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> UpdateFailedModsAsync(Guid serverId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "update-failed-mods", cancellationToken);
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
        ThrowIfReforgerAddons(server);
        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        var updateEvents = await GetModUpdateEventsAsync(serverId, cancellationToken);
        var entries = await dbContext.ModPresetEntries
            .Include(x => x.WorkshopMod)
            .Where(x => x.ModPresetId == preset.Id && x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ToListAsync(cancellationToken);
        var failedEntries = entries
            .Where(x => GetUpdateState(x.WorkshopMod, updateEvents).State == WorkshopModUpdateState.Failed)
            .ToArray();

        await DownloadAndUpdateEntriesAsync(server, failedEntries, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return failedEntries.Length;
    }

    private async Task<Guid> StartQueuedModUpdateAsync(
        Guid serverId,
        Guid? entryId,
        bool retryFailedOnly,
        string? userId,
        CancellationToken cancellationToken)
    {
        if (scopeFactory is null || updateCoordinator is null || operationTimeline is null)
        {
            throw new InvalidOperationException("Durable Workshop update operations are not available.");
        }

        var operationToken = updateCoordinator.Begin(serverId);
        try
        {
            var execution = await operationTimeline.CreateAsync(
                serverId,
                ScheduledActionKind.UpdateMods,
                "Workshop mod update queued.",
                cancellationToken);

            _ = Task.Run(
                () => RunQueuedModUpdateAsync(serverId, execution.Id, entryId, retryFailedOnly, userId, operationToken),
                CancellationToken.None);

            return execution.Id;
        }
        catch
        {
            updateCoordinator.Complete(serverId);
            throw;
        }
    }

    private async Task RunQueuedModUpdateAsync(
        Guid serverId,
        Guid executionId,
        Guid? entryId,
        bool retryFailedOnly,
        string? userId,
        CancellationToken operationToken)
    {
        await using var scope = scopeFactory!.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ServerModService>();
        await service.ExecuteQueuedModUpdateAsync(serverId, executionId, entryId, retryFailedOnly, userId, operationToken);
    }

    private async Task ExecuteQueuedModUpdateAsync(
        Guid serverId,
        Guid executionId,
        Guid? entryId,
        bool retryFailedOnly,
        string? userId,
        CancellationToken operationToken)
    {
        if (updateCoordinator is null || operationTimeline is null)
        {
            throw new InvalidOperationException("Durable Workshop update operations are not available.");
        }

        try
        {
            using var serverLock = await locks.AcquireServerLockAsync(serverId, "update-mods", operationToken);
            await operationTimeline.SkipStageAsync(executionId, OperationStageKind.ServerFileUpdate, "No server file update requested.", CancellationToken.None);
            await operationTimeline.SkipStageAsync(executionId, OperationStageKind.ConfigValidation, "No configuration validation requested.", CancellationToken.None);
            await operationTimeline.SkipStageAsync(executionId, OperationStageKind.Restart, "No restart requested.", CancellationToken.None);

            var server = await LoadServerWithDefinitionAsync(serverId, operationToken);
            var entries = await ResolveEntriesForQueuedUpdateAsync(serverId, entryId, retryFailedOnly, operationToken);
            var result = await DownloadAndUpdateEntriesAsync(server, entries, operationToken, executionId);
            await dbContext.SaveChangesAsync(CancellationToken.None);

            await operationTimeline.StartStageAsync(executionId, OperationStageKind.KeySync, "Synchronizing Workshop keys.", CancellationToken.None);
            var copiedKeys = await SyncKeysAsync(serverId, CancellationToken.None);
            await operationTimeline.CompleteStageAsync(executionId, OperationStageKind.KeySync, $"Synchronized {copiedKeys} key file(s).", CancellationToken.None);

            var state = result.FailedCount == 0 ? TaskExecutionState.Succeeded : TaskExecutionState.Failed;
            var message = result.FailedCount == 0
                ? $"Updated {result.UpdatedCount} Workshop item(s)."
                : $"Updated {result.UpdatedCount} Workshop item(s); {result.FailedCount} failed.";
            await operationTimeline.FinishAsync(executionId, state, message, CancellationToken.None);
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = serverId,
                EventType = state == TaskExecutionState.Succeeded ? "ModUpdateCompleted" : "ModUpdateFailed",
                Severity = state == TaskExecutionState.Succeeded ? "Information" : "Error",
                Message = message
            });
            await dbContext.SaveChangesAsync(CancellationToken.None);
            await realtimeNotifier.ServerChangedAsync(serverId, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            await operationTimeline.FinishAsync(executionId, TaskExecutionState.Cancelled, "Workshop mod update cancelled.", CancellationToken.None);
            await realtimeNotifier.ServerChangedAsync(serverId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            await operationTimeline.FailRunningStageAsync(executionId, ex.Message, CancellationToken.None);
            await operationTimeline.FinishAsync(executionId, TaskExecutionState.Failed, ex.Message, CancellationToken.None);
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = serverId,
                EventType = "ModUpdateFailed",
                Severity = "Error",
                Message = ex.Message
            });
            await dbContext.SaveChangesAsync(CancellationToken.None);
            await realtimeNotifier.ServerChangedAsync(serverId, CancellationToken.None);
        }
        finally
        {
            updateCoordinator.Complete(serverId);
        }
    }

    public async Task<int> SyncKeysAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerWithModsAsync(serverId, cancellationToken);
        if (server.GameDefinition?.Kind is not (GameKind.Arma3 or GameKind.DayZ or GameKind.DayZExperimental))
        {
            return 0;
        }

        var keysDirectory = GetKeysDirectory(server);
        Directory.CreateDirectory(keysDirectory);
        var keySources = server.ModAssignments
                     .SelectMany(x => x.ModPreset?.Entries ?? [])
                     .Where(x => x.IsEnabled)
                     .Select(x => x.WorkshopMod?.LocalPath)
                     .Where(x => !string.IsNullOrWhiteSpace(x) && Directory.Exists(x))
            .SelectMany(x => Directory.EnumerateFiles(x!, "*.bikey", SearchOption.AllDirectories)
                .Select(key => new ModKeySource(key, Path.GetDirectoryName(key)!)))
            .ToList();

        var synchronized = server.ModKeySyncMode switch
        {
            ModKeySyncMode.DirectFolderReference => CountDirectFolderKeys(keysDirectory),
            ModKeySyncMode.SymbolicLink => SyncKeySymbolicLinks(keysDirectory, keySources),
            ModKeySyncMode.WindowsDirectoryJunction => SyncKeyDirectoryJunctions(keysDirectory, keySources),
            _ => CopyKeys(keysDirectory, keySources)
        };

        var modeLabel = FormatKeySyncMode(server.ModKeySyncMode);
        var message = server.ModKeySyncMode == ModKeySyncMode.DirectFolderReference
            ? $"Using direct keys folder reference with {synchronized} key file(s): {keysDirectory}."
            : $"Synchronized {synchronized} key file(s) using {modeLabel}: {keysDirectory}.";

        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ModKeysSynced",
            Severity = "Information",
            Message = message
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return synchronized;
    }

    private static int CopyKeys(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        var copied = 0;
        foreach (var key in keySources)
        {
            var target = Path.Combine(keysDirectory, Path.GetFileName(key.Path));
            ReplaceExistingFileSystemEntry(target);
            File.Copy(key.Path, target, overwrite: true);
            copied++;
        }

        return copied;
    }

    private static int SyncKeySymbolicLinks(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        var linked = 0;
        foreach (var key in keySources)
        {
            var target = Path.Combine(keysDirectory, Path.GetFileName(key.Path));
            ReplaceExistingFileSystemEntry(target);
            File.CreateSymbolicLink(target, key.Path);
            linked++;
        }

        return linked;
    }

    private static int SyncKeyDirectoryJunctions(string keysDirectory, IReadOnlyList<ModKeySource> keySources)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException("Windows directory junction key sync is only supported on Windows.");
        }

        var linkedKeyCount = 0;
        var sourceDirectories = keySources
            .GroupBy(x => x.Directory, StringComparer.OrdinalIgnoreCase)
            .Select((group, index) => new
            {
                SourceDirectory = group.Key,
                KeyCount = group.Count(),
                LinkDirectory = Path.Combine(keysDirectory, $"mod-keys-{index + 1:000}-{SanitizeFileName(Path.GetFileName(Path.GetDirectoryName(group.Key)) ?? "mod")}")
            });

        foreach (var source in sourceDirectories)
        {
            ReplaceExistingFileSystemEntry(source.LinkDirectory);
            CreateWindowsJunction(source.LinkDirectory, source.SourceDirectory);
            linkedKeyCount += source.KeyCount;
        }

        return linkedKeyCount;
    }

    private static int CountDirectFolderKeys(string keysDirectory) =>
        Directory.Exists(keysDirectory)
            ? Directory.EnumerateFiles(keysDirectory, "*.bikey", SearchOption.AllDirectories).Count()
            : 0;

    private static string GetKeysDirectory(GameServer server) =>
        string.IsNullOrWhiteSpace(server.CustomKeysDirectory)
            ? Path.Combine(server.InstallationDirectory, "keys")
            : Path.GetFullPath(server.CustomKeysDirectory);

    private static string FormatKeySyncMode(ModKeySyncMode mode) => mode switch
    {
        ModKeySyncMode.SymbolicLink => "symbolic links",
        ModKeySyncMode.WindowsDirectoryJunction => "Windows directory junctions",
        ModKeySyncMode.DirectFolderReference => "direct folder reference",
        _ => "copy"
    };

    private static void ReplaceExistingFileSystemEntry(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
            return;
        }

        if (Directory.Exists(path))
        {
            Directory.Delete(path);
        }
    }

    private static void CreateWindowsJunction(string linkDirectory, string targetDirectory)
    {
        var result = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            ArgumentList = { "/c", $"mklink /J \"{linkDirectory}\" \"{targetDirectory}\"" },
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        }) ?? throw new InvalidOperationException("Failed to start mklink.");

        result.WaitForExit();
        if (result.ExitCode != 0)
        {
            var error = result.StandardError.ReadToEnd();
            var output = result.StandardOutput.ReadToEnd();
            throw new InvalidOperationException($"Failed to create directory junction: {error}{output}");
        }
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "mod" : sanitized;
    }

    private sealed record ModKeySource(string Path, string Directory);

    private async Task<IReadOnlyList<ModPresetEntry>> ResolveEntriesForQueuedUpdateAsync(
        Guid serverId,
        Guid? entryId,
        bool retryFailedOnly,
        CancellationToken cancellationToken)
    {
        if (entryId is not null)
        {
            var entry = await dbContext.ModPresetEntries
                .Include(x => x.WorkshopMod)
                .FirstOrDefaultAsync(x => x.Id == entryId.Value, cancellationToken)
                ?? throw new InvalidOperationException("Mod entry was not found.");
            return [entry];
        }

        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        var entries = await dbContext.ModPresetEntries
            .Include(x => x.WorkshopMod)
            .Where(x => x.ModPresetId == preset.Id && x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ToListAsync(cancellationToken);

        if (!retryFailedOnly)
        {
            return entries;
        }

        var updateEvents = await GetModUpdateEventsAsync(serverId, cancellationToken);
        return entries
            .Where(x => GetUpdateState(x.WorkshopMod, updateEvents).State == WorkshopModUpdateState.Failed)
            .ToArray();
    }

    private async Task<WorkshopUpdateResult> DownloadAndUpdateEntriesAsync(
        GameServer server,
        IReadOnlyList<ModPresetEntry> entries,
        CancellationToken cancellationToken,
        Guid? executionId = null)
    {
        if (server.GameDefinition?.SteamWorkshopAppId is null)
        {
            throw new InvalidOperationException("This game does not have a Steam Workshop application ID configured.");
        }

        var mods = entries
            .Select(x => x.WorkshopMod ?? throw new InvalidOperationException("Mod entry is missing Workshop data."))
            .Where(x => !string.IsNullOrWhiteSpace(x.WorkshopId))
            .DistinctBy(x => x.WorkshopId)
            .ToArray();
        if (mods.Length == 0)
        {
            if (executionId is not null && operationTimeline is not null)
            {
                await operationTimeline.SkipStageAsync(executionId.Value, OperationStageKind.SteamLogin, "No Workshop items need updating.", cancellationToken);
                await operationTimeline.SkipStageAsync(executionId.Value, OperationStageKind.WorkshopBatchUpdate, "No Workshop items need updating.", cancellationToken);
            }

            return new WorkshopUpdateResult(0, 0);
        }

        if (executionId is not null && operationTimeline is not null)
        {
            await operationTimeline.StartStageAsync(executionId.Value, OperationStageKind.SteamLogin, "Preparing SteamCMD login.", cancellationToken);
        }

        var credentials = await steamCredentialStore.GetAsync(cancellationToken);
        var steamGuardCode = await steamCredentialStore.ConsumeSteamGuardCodeAsync(cancellationToken);
        var steamSession = await steamCredentialStore.GetSessionStatusAsync(cancellationToken);
        var preferCachedLogin = ShouldUseCachedSteamLogin(credentials, steamGuardCode, steamSession, server.SteamCmdDirectory);
        if (executionId is not null && operationTimeline is not null)
        {
            await operationTimeline.CompleteStageAsync(
                executionId.Value,
                OperationStageKind.SteamLogin,
                preferCachedLogin ? "Using cached Steam login." : $"Using Steam login {credentials.LoginName}.",
                cancellationToken);
        }

        var request = new SteamCmdWorkshopBatchRequest(
            server.Id,
            server.SteamCmdDirectory,
            server.GameDefinition.SteamWorkshopAppId.Value,
            mods.Select(x => x.WorkshopId).ToArray(),
            GetWorkshopDownloadRoot(server),
            credentials.LoginName,
            credentials.Password,
            steamGuardCode,
            [],
            PreferCachedLogin: preferCachedLogin);

        var failed = false;
        var steamGuardRequired = false;
        SteamCmdFailure? steamCmdFailure = null;
        var failedWorkshopIds = new HashSet<string>(StringComparer.Ordinal);
        var retrySettings = await applicationSettings.GetSteamCmdRetrySettingsAsync(cancellationToken);
        if (executionId is not null && operationTimeline is not null)
        {
            await operationTimeline.StartStageAsync(executionId.Value, OperationStageKind.WorkshopBatchUpdate, $"Updating {mods.Length} Workshop item(s).", cancellationToken);
        }

        for (var attempt = 1; attempt <= retrySettings.NormalizedMaximumAttempts; attempt++)
        {
            failed = false;
            steamCmdFailure = null;
            failedWorkshopIds.Clear();
            if (executionId is not null && operationTimeline is not null)
            {
                await operationTimeline.StartStageAsync(
                    executionId.Value,
                    OperationStageKind.WorkshopBatchUpdate,
                    SteamCmdRetryPolicy.GetAttemptMessage($"Updating {mods.Length} Workshop item(s).", attempt, retrySettings),
                    cancellationToken);
            }

            await foreach (var output in steamCmdService.DownloadWorkshopItemsAsync(request, cancellationToken))
            {
                consoleBuffer.Append(server.Id, output.Line, output.IsError);
                await realtimeNotifier.ConsoleLineAsync(server.Id, output, cancellationToken);
                if (executionId is not null && operationTimeline is not null)
                {
                    await operationTimeline.AppendOutputAsync(executionId.Value, output.Line, output.IsError, SteamCmdProgressParser.Parse(output.Line), cancellationToken);
                }

                if (output.IsError)
                {
                    var failure = SteamCmdOutputClassifier.Classify(output.Line);
                    if (failure is not null && failure.Kind != SteamCmdFailureKind.SteamGuardRequired)
                    {
                        steamCmdFailure ??= failure;
                        if (!string.IsNullOrWhiteSpace(failure.WorkshopId))
                        {
                            failedWorkshopIds.Add(failure.WorkshopId);
                        }
                    }

                    if (failure?.Kind == SteamCmdFailureKind.SteamGuardRequired)
                    {
                        steamGuardRequired = true;
                        await steamCredentialStore.InvalidateSessionAsync(cancellationToken);
                        if (executionId is not null && operationTimeline is not null)
                        {
                            await operationTimeline.CompleteStageAsync(
                                executionId.Value,
                                OperationStageKind.SteamLogin,
                                failure.Message,
                                cancellationToken);
                        }

                        continue;
                    }

                    failed = true;
                    foreach (var workshopId in ExtractFailedWorkshopIds(output.Line))
                    {
                        failedWorkshopIds.Add(workshopId);
                    }
                }
            }

            if (!SteamCmdRetryPolicy.ShouldRetry(failed, steamCmdFailure, attempt, retrySettings))
            {
                break;
            }

            var retryMessage = SteamCmdRetryPolicy.GetRetryMessage(steamCmdFailure, attempt + 1, retrySettings);
            consoleBuffer.Append(server.Id, retryMessage, isError: false);
            await realtimeNotifier.ConsoleLineAsync(server.Id, new SteamCmdOutput(DateTimeOffset.UtcNow, retryMessage, false), cancellationToken);
            if (executionId is not null && operationTimeline is not null)
            {
                await operationTimeline.AppendOutputAsync(executionId.Value, retryMessage, false, null, cancellationToken);
                await operationTimeline.StartStageAsync(executionId.Value, OperationStageKind.WorkshopBatchUpdate, retryMessage, cancellationToken);
            }

            await Task.Delay(SteamCmdRetryPolicy.GetRetryDelay(retrySettings), cancellationToken);
        }

        if (failed)
        {
            foreach (var outputId in mods.Select(x => x.WorkshopId))
            {
                if (steamCmdFailure?.WorkshopId is null)
                {
                    failedWorkshopIds.Add(outputId);
                }
            }
        }

        if (!steamGuardRequired && !string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase))
        {
            await steamCredentialStore.MarkSessionValidatedAsync(credentials.LoginName, server.SteamCmdDirectory, cancellationToken);
        }

        if (failed && failedWorkshopIds.Count == 0)
        {
            foreach (var mod in mods)
            {
                failedWorkshopIds.Add(mod.WorkshopId);
            }
        }

        foreach (var mod in mods)
        {
            if (failedWorkshopIds.Contains(mod.WorkshopId))
            {
                dbContext.ServerEvents.Add(new ServerEvent
                {
                    GameServerId = server.Id,
                    EventType = "ModUpdateFailed",
                    Severity = "Error",
                    Message = steamCmdFailure?.WorkshopId == mod.WorkshopId
                        ? steamCmdFailure.Message
                        : $"Workshop item {mod.WorkshopId} failed to update."
                });
                continue;
            }

            mod.LocalPath = GetWorkshopItemPath(server, mod.WorkshopId);
            mod.LastUpdatedAt = DateTimeOffset.UtcNow;
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "ModUpdated",
                Severity = "Information",
                Message = $"Workshop item {mod.WorkshopId} was updated."
            });
        }

        var failedCount = failedWorkshopIds.Count;
        var updatedCount = mods.Length - failedCount;
        if (executionId is not null && operationTimeline is not null)
        {
            if (failedCount > 0)
            {
                await operationTimeline.FailStageAsync(
                    executionId.Value,
                    OperationStageKind.WorkshopBatchUpdate,
                    steamCmdFailure?.Message ?? $"{failedCount} Workshop item(s) failed to update.",
                    cancellationToken);
            }
            else
            {
                await operationTimeline.CompleteStageAsync(executionId.Value, OperationStageKind.WorkshopBatchUpdate, $"Updated {updatedCount} Workshop item(s).", cancellationToken);
            }
        }

        return new WorkshopUpdateResult(updatedCount, failedCount);
    }

    private async Task<ModPreset> EnsurePresetAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var assignment = await dbContext.ServerModAssignments
            .Include(x => x.ModPreset)
            .FirstOrDefaultAsync(x => x.GameServerId == serverId, cancellationToken);
        if (assignment?.ModPreset is not null)
        {
            return assignment.ModPreset;
        }

        var preset = new ModPreset
        {
            GameDefinitionId = server.GameDefinitionId,
            Name = $"{server.Name} Mods"
        };
        dbContext.ModPresets.Add(preset);
        dbContext.ServerModAssignments.Add(new ServerModAssignment
        {
            GameServerId = server.Id,
            ModPresetId = preset.Id
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return preset;
    }

    private async Task<IReadOnlyDictionary<string, ServerEvent>> GetModUpdateEventsAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var events = await dbContext.ServerEvents
            .Where(x => x.GameServerId == serverId && (x.EventType == "ModUpdated" || x.EventType == "ModUpdateFailed"))
            .ToListAsync(cancellationToken);

        return events
            .Select(x => new { Event = x, WorkshopId = ExtractFirstWorkshopId(x.Message) })
            .Where(x => !string.IsNullOrWhiteSpace(x.WorkshopId))
            .GroupBy(x => x.WorkshopId!, StringComparer.Ordinal)
            .ToDictionary(
                x => x.Key,
                x => x.OrderByDescending(y => y.Event.CreatedAt).First().Event,
                StringComparer.Ordinal);
    }

    private static ServerModEntryModel ToModel(ModPresetEntry entry, IReadOnlyDictionary<string, ServerEvent> updateEvents)
    {
        var mod = entry.WorkshopMod;
        var localPath = mod?.LocalPath ?? "";
        var localPathExists = !string.IsNullOrWhiteSpace(localPath) && Directory.Exists(localPath);
        var status = GetUpdateState(mod, updateEvents);
        return new ServerModEntryModel(
            entry.Id,
            entry.WorkshopModId,
            mod?.WorkshopId ?? "",
            mod?.Title ?? "",
            localPath,
            entry.SortOrder,
            entry.IsEnabled,
            entry.IsServerSide,
            entry.IsHeadlessClientSide,
            mod?.IsClientSide ?? true,
            localPathExists,
            status.State,
            mod?.LastUpdatedAt,
            mod?.RemoteUpdatedAt,
            status.Message,
            status.EventAt);
    }

    private static (WorkshopModUpdateState State, string? Message, DateTimeOffset? EventAt) GetUpdateState(
        WorkshopMod? mod,
        IReadOnlyDictionary<string, ServerEvent> updateEvents)
    {
        if (mod is null || string.IsNullOrWhiteSpace(mod.WorkshopId))
        {
            return (WorkshopModUpdateState.NotDownloaded, null, null);
        }

        updateEvents.TryGetValue(mod.WorkshopId, out var lastEvent);
        var lastEventIsNewer = lastEvent is not null
            && (mod.LastUpdatedAt is null || lastEvent.CreatedAt >= mod.LastUpdatedAt.Value);
        if (lastEventIsNewer && lastEvent!.EventType == "ModUpdateFailed")
        {
            return (WorkshopModUpdateState.Failed, lastEvent.Message, lastEvent.CreatedAt);
        }

        if (!string.IsNullOrWhiteSpace(mod.LocalPath) && !Directory.Exists(mod.LocalPath))
        {
            return (WorkshopModUpdateState.Missing, "Local mod folder is missing.", lastEvent?.CreatedAt);
        }

        if (mod.LastUpdatedAt is not null && mod.RemoteUpdatedAt is not null && mod.RemoteUpdatedAt.Value > mod.LastUpdatedAt.Value)
        {
            return (WorkshopModUpdateState.UpdateAvailable, "Workshop item has changed since the last successful download.", lastEvent?.CreatedAt);
        }

        if (mod.LastUpdatedAt is not null || (!string.IsNullOrWhiteSpace(mod.LocalPath) && Directory.Exists(mod.LocalPath)))
        {
            return (WorkshopModUpdateState.Current, lastEvent?.Message, lastEvent?.CreatedAt);
        }

        return (WorkshopModUpdateState.NotDownloaded, lastEvent?.Message, lastEvent?.CreatedAt);
    }

    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers.FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private async Task<GameServer> LoadServerWithDefinitionAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers.Include(x => x.GameDefinition).FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private async Task<GameServer> LoadServerWithModsAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Include(x => x.ModAssignments)
                .ThenInclude(x => x.ModPreset)
                    .ThenInclude(x => x!.Entries)
                        .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private static string GetWorkshopDownloadRoot(GameServer server) =>
        Path.Combine(server.InstallationDirectory, "workshop");

    private static string GetWorkshopItemPath(GameServer server, string workshopId) =>
        Path.Combine(GetWorkshopDownloadRoot(server), "steamapps", "workshop", "content", server.GameDefinition!.SteamWorkshopAppId!.Value.ToString(), workshopId);

    private async Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveMetadataAsync(
        IReadOnlyList<string> workshopIds,
        CancellationToken cancellationToken)
    {
        try
        {
            return await metadataResolver.ResolveAsync(workshopIds, cancellationToken);
        }
        catch
        {
            return new Dictionary<string, WorkshopFileMetadata>(StringComparer.Ordinal);
        }
    }

    private async Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveReforgerMetadataAsync(
        IReadOnlyList<string> addonIds,
        CancellationToken cancellationToken)
    {
        if (reforgerWorkshopResolver is null)
        {
            throw new InvalidOperationException("Reforger Workshop metadata resolver is not configured.");
        }

        var assets = await reforgerWorkshopResolver.ResolveWithDependenciesAsync(addonIds, cancellationToken);
        return assets.ToDictionary(
            x => x.AddonId,
            x => new WorkshopFileMetadata(x.AddonId, x.Name, x.FileSizeBytes, x.UpdatedAt, x.Version),
            StringComparer.Ordinal);
    }

    private async Task<int> RefreshMetadataAsync(IReadOnlyList<WorkshopMod> mods, CancellationToken cancellationToken)
    {
        var ids = mods
            .Select(x => x.WorkshopId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (ids.Length == 0)
        {
            return 0;
        }

        var metadata = await ResolveMetadataAsync(ids, cancellationToken);
        var changed = ApplyMetadata(mods, metadata);
        await dbContext.SaveChangesAsync(cancellationToken);
        return changed;
    }

    private static int ApplyMetadata(
        IReadOnlyList<WorkshopMod> mods,
        IReadOnlyDictionary<string, WorkshopFileMetadata> metadata)
    {
        var changed = 0;
        foreach (var mod in mods)
        {
            if (!metadata.TryGetValue(mod.WorkshopId, out var item))
            {
                continue;
            }

            var before = (mod.Title, mod.InstalledSizeBytes, mod.RemoteUpdatedAt, mod.RemoteVersion);
            if (ShouldReplaceTitle(mod.Title, mod.WorkshopId, null))
            {
                mod.Title = ResolveTitle(mod.WorkshopId, null, metadata);
            }

            mod.InstalledSizeBytes = item.FileSizeBytes ?? mod.InstalledSizeBytes;
            mod.RemoteUpdatedAt = item.UpdatedAt ?? mod.RemoteUpdatedAt;
            mod.RemoteVersion = item.Version ?? mod.RemoteVersion;
            if (before != (mod.Title, mod.InstalledSizeBytes, mod.RemoteUpdatedAt, mod.RemoteVersion))
            {
                changed++;
            }
        }

        return changed;
    }

    private static string ResolveTitle(
        string workshopId,
        string? requestedTitle,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata)
    {
        if (!string.IsNullOrWhiteSpace(requestedTitle) && !string.Equals(requestedTitle.Trim(), workshopId, StringComparison.Ordinal))
        {
            return requestedTitle.Trim();
        }

        if (metadata?.TryGetValue(workshopId, out var item) == true && !string.IsNullOrWhiteSpace(item.Title))
        {
            return item.Title.Trim();
        }

        return $"Workshop {workshopId}";
    }

    private static long? ResolveSize(
        string workshopId,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata) =>
        metadata?.TryGetValue(workshopId, out var item) == true ? item.FileSizeBytes : null;

    private static DateTimeOffset? ResolveRemoteUpdatedAt(
        string workshopId,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata) =>
        metadata?.TryGetValue(workshopId, out var item) == true ? item.UpdatedAt : null;

    private static string? ResolveVersion(
        string workshopId,
        IReadOnlyDictionary<string, WorkshopFileMetadata>? metadata) =>
        metadata?.TryGetValue(workshopId, out var item) == true ? item.Version : null;

    private static bool ShouldReplaceTitle(string currentTitle, string workshopId, string? requestedTitle)
    {
        if (!string.IsNullOrWhiteSpace(requestedTitle))
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(currentTitle)
            || string.Equals(currentTitle, workshopId, StringComparison.Ordinal)
            || string.Equals(currentTitle, $"Workshop {workshopId}", StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> ExtractWorkshopIds(string value, bool usesReforgerAddons) =>
        Regex.Matches(
                value,
                usesReforgerAddons ? @"(?<![A-Fa-f0-9])[A-Fa-f0-9]{16}(?![A-Fa-f0-9])" : @"\d{4,}",
                RegexOptions.CultureInvariant)
            .Select(x => usesReforgerAddons ? x.Value.ToUpperInvariant() : x.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string NormalizeWorkshopId(string workshopId, bool usesReforgerAddons)
    {
        workshopId = workshopId.Trim();
        if (usesReforgerAddons)
        {
            if (!Regex.IsMatch(workshopId, @"\A[A-Fa-f0-9]{16}\z", RegexOptions.CultureInvariant))
            {
                throw new InvalidOperationException("Reforger add-on ID must be a 16-character hexadecimal value.");
            }

            return workshopId.ToUpperInvariant();
        }

        if (string.IsNullOrWhiteSpace(workshopId) || !workshopId.All(char.IsDigit))
        {
            throw new InvalidOperationException("Workshop ID must contain digits only.");
        }

        return workshopId;
    }

    private static void ThrowIfReforgerAddons(GameServer server)
    {
        if (server.GameDefinition?.UsesReforgerAddons == true)
        {
            throw new InvalidOperationException("Reforger add-ons are applied through server.json game.mods and are downloaded by Arma Reforger on start; SteamCMD Workshop update actions are not supported.");
        }
    }

    private static IReadOnlyList<string> ExtractFailedWorkshopIds(string line) =>
        Regex.Matches(line, @"(?:item|workshop item)\s+(?<id>\d+).*?(?:failed|failure)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(x => x.Groups["id"].Value)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string? ExtractFirstWorkshopId(string value) =>
        Regex.Match(value, @"\d+", RegexOptions.CultureInvariant) is { Success: true } match
            ? match.Value
            : null;

    private static bool IsSteamGuardRequired(string line) =>
        line.Contains("steam guard code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("two-factor code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("2fa code required", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldUseCachedSteamLogin(
        SteamCredentials credentials,
        string? steamGuardCode,
        SteamSessionStatus session,
        string steamCmdDirectory) =>
        string.IsNullOrWhiteSpace(steamGuardCode)
        && !string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase)
        && session.ValidatedAt is not null
        && string.Equals(session.LoginName, credentials.LoginName, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(session.SteamCmdDirectory)
        && string.Equals(Path.GetFullPath(session.SteamCmdDirectory), Path.GetFullPath(steamCmdDirectory), StringComparison.OrdinalIgnoreCase);

    private sealed record WorkshopUpdateResult(int UpdatedCount, int FailedCount);
}
