using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerModService(
    ApplicationDbContext dbContext,
    ISteamCmdService steamCmdService,
    ISteamCredentialStore steamCredentialStore,
    IServerConsoleBuffer consoleBuffer,
    IRealtimeNotifier realtimeNotifier,
    IWorkshopCollectionResolver collectionResolver,
    IOperationLockManager locks)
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
        CancellationToken cancellationToken)
    {
        await AddWorkshopIdAsync(serverId, workshopId, title, localPath, isServerSide, isClientSide, cancellationToken);
    }

    public async Task<int> AddManyAsync(
        Guid serverId,
        string workshopIds,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken)
    {
        var ids = ExtractWorkshopIds(workshopIds);
        if (ids.Count == 0)
        {
            throw new InvalidOperationException("Enter at least one numeric Workshop ID.");
        }

        var added = 0;
        foreach (var id in ids)
        {
            if (await AddWorkshopIdAsync(serverId, id, null, null, isServerSide, isClientSide, cancellationToken))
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
        CancellationToken cancellationToken)
    {
        var ids = await collectionResolver.ResolveWorkshopIdsAsync(collectionIdOrUrl, cancellationToken);
        if (ids.Count == 0)
        {
            throw new InvalidOperationException("No Workshop items were found in that collection.");
        }

        var added = 0;
        foreach (var id in ids)
        {
            if (await AddWorkshopIdAsync(serverId, id, null, null, isServerSide, isClientSide, cancellationToken))
            {
                added++;
            }
        }

        return added;
    }

    private async Task<bool> AddWorkshopIdAsync(
        Guid serverId,
        string workshopId,
        string? title,
        string? localPath,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken)
    {
        workshopId = workshopId.Trim();
        if (string.IsNullOrWhiteSpace(workshopId) || !workshopId.All(char.IsDigit))
        {
            throw new InvalidOperationException("Workshop ID must contain digits only.");
        }

        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        var mod = await dbContext.WorkshopMods.FirstOrDefaultAsync(
            x => x.GameDefinitionId == server.GameDefinitionId && x.WorkshopId == workshopId,
            cancellationToken);

        if (mod is null)
        {
            mod = new WorkshopMod
            {
                GameDefinitionId = server.GameDefinitionId,
                WorkshopId = workshopId,
                Title = string.IsNullOrWhiteSpace(title) ? $"Workshop {workshopId}" : title.Trim(),
                LocalPath = string.IsNullOrWhiteSpace(localPath) ? "" : Path.GetFullPath(localPath),
                IsServerSide = isServerSide,
                IsClientSide = isClientSide
            };
            dbContext.WorkshopMods.Add(mod);
        }
        else
        {
            mod.Title = string.IsNullOrWhiteSpace(title) ? mod.Title : title.Trim();
            mod.LocalPath = string.IsNullOrWhiteSpace(localPath) ? mod.LocalPath : Path.GetFullPath(localPath);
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
            IsServerSide = isServerSide
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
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

    public async Task MoveAsync(Guid entryId, int direction, CancellationToken cancellationToken)
    {
        var entry = await dbContext.ModPresetEntries.FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");
        var entries = await dbContext.ModPresetEntries
            .Where(x => x.ModPresetId == entry.ModPresetId)
            .OrderBy(x => x.SortOrder)
            .ToListAsync(cancellationToken);
        var index = entries.FindIndex(x => x.Id == entryId);
        var targetIndex = index + Math.Sign(direction);
        if (index < 0 || targetIndex < 0 || targetIndex >= entries.Count)
        {
            return;
        }

        (entries[index].SortOrder, entries[targetIndex].SortOrder) = (entries[targetIndex].SortOrder, entries[index].SortOrder);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateModAsync(Guid serverId, Guid entryId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "update-mod", cancellationToken);
        var server = await LoadServerWithDefinitionAsync(serverId, cancellationToken);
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

    public async Task<int> SyncKeysAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerWithModsAsync(serverId, cancellationToken);
        if (server.GameDefinition?.Kind is not (GameKind.Arma3 or GameKind.DayZ or GameKind.DayZExperimental))
        {
            return 0;
        }

        var keysDirectory = Path.Combine(server.InstallationDirectory, "keys");
        Directory.CreateDirectory(keysDirectory);
        var copied = 0;
        foreach (var path in server.ModAssignments
                     .SelectMany(x => x.ModPreset?.Entries ?? [])
                     .Where(x => x.IsEnabled)
                     .Select(x => x.WorkshopMod?.LocalPath)
                     .Where(x => !string.IsNullOrWhiteSpace(x) && Directory.Exists(x)))
        {
            foreach (var key in Directory.EnumerateFiles(path!, "*.bikey", SearchOption.AllDirectories))
            {
                var target = Path.Combine(keysDirectory, Path.GetFileName(key));
                File.Copy(key, target, overwrite: true);
                copied++;
            }
        }

        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ModKeysSynced",
            Severity = "Information",
            Message = $"Synchronized {copied} key file(s)."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return copied;
    }

    private async Task DownloadAndUpdateEntriesAsync(GameServer server, IReadOnlyList<ModPresetEntry> entries, CancellationToken cancellationToken)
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
            return;
        }

        var credentials = await steamCredentialStore.GetAsync(cancellationToken);
        var steamGuardCode = await steamCredentialStore.ConsumeSteamGuardCodeAsync(cancellationToken);
        var steamSession = await steamCredentialStore.GetSessionStatusAsync(cancellationToken);
        var preferCachedLogin = ShouldUseCachedSteamLogin(credentials, steamGuardCode, steamSession, server.SteamCmdDirectory);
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
        var failedWorkshopIds = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var output in steamCmdService.DownloadWorkshopItemsAsync(request, cancellationToken))
        {
            consoleBuffer.Append(server.Id, output.Line, output.IsError);
            await realtimeNotifier.ConsoleLineAsync(server.Id, output, cancellationToken);
            if (output.IsError)
            {
                failed = true;
                foreach (var workshopId in ExtractFailedWorkshopIds(output.Line))
                {
                    failedWorkshopIds.Add(workshopId);
                }

                if (IsSteamGuardRequired(output.Line))
                {
                    steamGuardRequired = true;
                    await steamCredentialStore.InvalidateSessionAsync(cancellationToken);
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
                    Message = $"Workshop item {mod.WorkshopId} failed to update."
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
            mod?.IsClientSide ?? true,
            localPathExists,
            status.State,
            mod?.LastUpdatedAt,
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

    private static IReadOnlyList<string> ExtractWorkshopIds(string value) =>
        Regex.Matches(value, @"\d{4,}", RegexOptions.CultureInvariant)
            .Select(x => x.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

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
}
