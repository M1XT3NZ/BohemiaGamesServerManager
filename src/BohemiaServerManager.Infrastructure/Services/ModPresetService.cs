using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net;
using System.Xml.Linq;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ModPresetService(
    ApplicationDbContext dbContext,
    IWorkshopFileMetadataResolver metadataResolver,
    IWorkshopCollectionResolver collectionResolver,
    IRealtimeNotifier realtimeNotifier,
    ServerModService serverModService,
    IReforgerWorkshopResolver? reforgerWorkshopResolver = null)
{
    private const string ExportFormat = "BohemiaServerManager.ModPreset";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<ModPresetSummaryModel>> ListAsync(CancellationToken cancellationToken)
    {
        var presets = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .Include(x => x.Entries)
            .ToListAsync(cancellationToken);

        var assignments = await dbContext.ServerModAssignments.ToListAsync(cancellationToken);

        return presets
            .OrderBy(x => x.GameDefinition?.Name ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => new ModPresetSummaryModel(
                x.Id,
                x.GameDefinitionId,
                x.Name,
                FormatGameName(x.GameDefinition),
                x.Entries.Count,
                assignments.Count(y => y.ModPresetId == x.Id)))
            .ToArray();
    }

    public async Task<ModPresetDetailModel> GetAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .Include(x => x.Entries)
                .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        var servers = await dbContext.GameServers
            .Where(x => x.GameDefinitionId == preset.GameDefinitionId)
            .Include(x => x.ModAssignments)
            .ToListAsync(cancellationToken);

        var assignedServerIds = await dbContext.ServerModAssignments
            .Where(x => x.ModPresetId == preset.Id)
            .Select(x => x.GameServerId)
            .ToListAsync(cancellationToken);
        var assignedSet = assignedServerIds.ToHashSet();

        return new ModPresetDetailModel(
            preset.Id,
            preset.GameDefinitionId,
            preset.Name,
            FormatGameName(preset.GameDefinition),
            preset.Entries
                .OrderBy(x => x.SortOrder)
                .Select(ToModel)
                .ToArray(),
            servers
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => new ModPresetServerAssignmentModel(x.Id, x.Name, assignedSet.Contains(x.Id)))
                .ToArray());
    }

    public async Task<Guid> CreateAsync(Guid gameDefinitionId, string name, CancellationToken cancellationToken)
    {
        var gameExists = await dbContext.GameDefinitions.AnyAsync(x => x.Id == gameDefinitionId, cancellationToken);
        if (!gameExists)
        {
            throw new InvalidOperationException("Select a valid game.");
        }

        var cleanName = CleanName(name);
        var preset = new ModPreset
        {
            GameDefinitionId = gameDefinitionId,
            Name = cleanName
        };

        dbContext.ModPresets.Add(preset);
        await dbContext.SaveChangesAsync(cancellationToken);
        return preset.Id;
    }

    public async Task RenameAsync(Guid presetId, string name, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");
        preset.Name = CleanName(name);
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyPresetServersChangedAsync(presetId, cancellationToken);
    }

    public async Task<Guid> DuplicateAsync(Guid presetId, string? name, CancellationToken cancellationToken)
    {
        var source = await dbContext.ModPresets
            .Include(x => x.Entries)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        var copy = new ModPreset
        {
            GameDefinitionId = source.GameDefinitionId,
            Name = CleanName(string.IsNullOrWhiteSpace(name) ? $"{source.Name} Copy" : name)
        };

        dbContext.ModPresets.Add(copy);
        foreach (var entry in source.Entries.OrderBy(x => x.SortOrder))
        {
            dbContext.ModPresetEntries.Add(new ModPresetEntry
            {
                ModPresetId = copy.Id,
                WorkshopModId = entry.WorkshopModId,
                SortOrder = entry.SortOrder,
                IsEnabled = entry.IsEnabled,
                IsServerSide = entry.IsServerSide,
                IsHeadlessClientSide = entry.IsHeadlessClientSide
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return copy.Id;
    }

    public async Task<int> CopyEntriesAsync(Guid targetPresetId, Guid sourcePresetId, CancellationToken cancellationToken)
    {
        if (targetPresetId == sourcePresetId)
        {
            throw new InvalidOperationException("Select a different source preset.");
        }

        var target = await dbContext.ModPresets
            .Include(x => x.Entries)
            .FirstOrDefaultAsync(x => x.Id == targetPresetId, cancellationToken)
            ?? throw new InvalidOperationException("Target mod preset was not found.");
        var source = await dbContext.ModPresets
            .Include(x => x.Entries)
            .FirstOrDefaultAsync(x => x.Id == sourcePresetId, cancellationToken)
            ?? throw new InvalidOperationException("Source mod preset was not found.");

        if (target.GameDefinitionId != source.GameDefinitionId)
        {
            throw new InvalidOperationException("Mods can only be copied between presets for the same game branch.");
        }

        var existingModIds = target.Entries.Select(x => x.WorkshopModId).ToHashSet();
        var nextSort = target.Entries.Select(x => (int?)x.SortOrder).Max() ?? 0;
        var copied = 0;
        foreach (var entry in source.Entries.OrderBy(x => x.SortOrder))
        {
            if (!existingModIds.Add(entry.WorkshopModId))
            {
                continue;
            }

            nextSort += 10;
            dbContext.ModPresetEntries.Add(new ModPresetEntry
            {
                ModPresetId = target.Id,
                WorkshopModId = entry.WorkshopModId,
                SortOrder = nextSort,
                IsEnabled = entry.IsEnabled,
                IsServerSide = entry.IsServerSide,
                IsHeadlessClientSide = entry.IsHeadlessClientSide
            });
            copied++;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyPresetServersChangedAsync(target.Id, cancellationToken);
        return copied;
    }

    public async Task DeleteAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");
        var assignedServerIds = await GetServerIdsForPresetAsync(preset.Id, cancellationToken);

        dbContext.ServerModAssignments.RemoveRange(dbContext.ServerModAssignments.Where(x => x.ModPresetId == preset.Id));
        dbContext.ModPresetEntries.RemoveRange(dbContext.ModPresetEntries.Where(x => x.ModPresetId == preset.Id));
        dbContext.ModPresets.Remove(preset);
        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyServersChangedAsync(assignedServerIds, cancellationToken);
    }

    public async Task<string> ExportJsonAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .Include(x => x.Entries)
                .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        if (preset.GameDefinition is null)
        {
            throw new InvalidOperationException("Preset game definition was not loaded.");
        }

        var model = new ModPresetExportModel(
            ExportFormat,
            2,
            preset.Name,
            preset.GameDefinition.Kind,
            preset.GameDefinition.Branch,
            preset.Entries
                .OrderBy(x => x.SortOrder)
                .Select(x => new ModPresetExportEntryModel(
                    x.WorkshopMod?.WorkshopId ?? "",
                    x.WorkshopMod?.Title ?? "",
                    x.SortOrder,
                    x.IsEnabled,
                    x.IsServerSide,
                    x.IsHeadlessClientSide,
                    x.WorkshopMod?.IsClientSide ?? true))
                .Where(x => !string.IsNullOrWhiteSpace(x.WorkshopId))
                .ToArray());

        return JsonSerializer.Serialize(model, JsonOptions);
    }

    public async Task<string> ExportArma3LauncherHtmlAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .Include(x => x.Entries)
                .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        if (preset.GameDefinition?.Kind != GameKind.Arma3)
        {
            throw new InvalidOperationException("Arma 3 Launcher export is only available for Arma 3 presets.");
        }

        var mods = preset.Entries
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .Select(x => x.WorkshopMod)
            .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.WorkshopId))
            .Cast<WorkshopMod>()
            .DistinctBy(x => x.WorkshopId)
            .ToArray();

        if (mods.Length == 0)
        {
            throw new InvalidOperationException("Preset has no enabled Workshop mods to export.");
        }

        var rows = string.Join(
            Environment.NewLine,
            mods.Select(mod =>
                $"""
                    <tr data-type="ModContainer">
                      <td data-type="DisplayName">{Html(mod.Title)}</td>
                      <td><span class="from-steam">Steam</span></td>
                      <td><a href="https://steamcommunity.com/sharedfiles/filedetails/?id={Html(mod.WorkshopId)}" data-type="Link">https://steamcommunity.com/sharedfiles/filedetails/?id={Html(mod.WorkshopId)}</a></td>
                    </tr>
                """));

        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <html>
              <head>
                <meta name="arma:Type" content="preset" />
                <meta name="arma:PresetName" content="{Html(preset.Name)}" />
              </head>
              <body>
                <div class="mod-list">
                  <table>
            {rows}
                  </table>
                </div>
              </body>
            </html>
            """;
    }

    public async Task<ModPresetImportResult> ImportAsync(
        string fileName,
        string content,
        string? nameOverride,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidOperationException("Import file is empty.");
        }

        var trimmed = content.TrimStart();
        if (trimmed.StartsWith("{", StringComparison.Ordinal))
        {
            return await ImportJsonAsync(content, nameOverride, cancellationToken);
        }

        if (LooksLikeArma3LauncherPreset(fileName, content))
        {
            return await ImportArma3LauncherPresetAsync(content, nameOverride, cancellationToken);
        }

        throw new InvalidOperationException("Unsupported preset file. Import a manager JSON preset or an Arma 3 Launcher HTML preset.");
    }

    public async Task<ModPresetImportResult> ImportJsonAsync(
        string json,
        string? nameOverride,
        CancellationToken cancellationToken)
    {
        var model = JsonSerializer.Deserialize<ModPresetExportModel>(json, JsonOptions)
            ?? throw new InvalidOperationException("Preset JSON could not be read.");
        if (!string.Equals(model.Format, ExportFormat, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("This JSON file is not a supported mod preset export.");
        }

        var game = await dbContext.GameDefinitions.FirstOrDefaultAsync(
            x => x.Kind == model.GameKind && x.Branch == model.Branch,
            cancellationToken)
            ?? throw new InvalidOperationException("The preset game definition is not available.");
        var name = CleanName(string.IsNullOrWhiteSpace(nameOverride) ? model.Name : nameOverride);
        var items = model.Mods
            .OrderBy(x => x.SortOrder)
            .Select(x => new ImportedWorkshopMod(
                x.WorkshopId,
                x.Title,
                x.IsEnabled,
                x.IsServerSide,
                x.IsHeadlessClientSide,
                x.IsClientSide))
            .ToArray();

        return await CreateImportedPresetAsync(game.Id, name, items, cancellationToken);
    }

    public async Task<ModPresetImportResult> ImportArma3LauncherPresetAsync(
        string html,
        string? nameOverride,
        CancellationToken cancellationToken)
    {
        var name = CleanName(string.IsNullOrWhiteSpace(nameOverride) ? ExtractArma3PresetName(html) ?? "Arma 3 Launcher Preset" : nameOverride);
        var items = ExtractArma3LauncherMods(html);
        if (items.Count == 0)
        {
            throw new InvalidOperationException("No Steam Workshop mods were found in the Arma 3 Launcher preset.");
        }

        return await CreateImportedPresetAsync(KnownIds.Arma3Definition, name, items, cancellationToken);
    }

    public async Task<int> AddManyAsync(
        Guid presetId,
        string workshopIds,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken,
        bool isHeadlessClientSide = false)
    {
        var preset = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        var ids = ExtractWorkshopIds(workshopIds, preset.GameDefinition?.UsesReforgerAddons == true);
        if (ids.Count == 0)
        {
            throw new InvalidOperationException(preset.GameDefinition?.UsesReforgerAddons == true
                ? "Enter at least one 16-character Reforger add-on ID."
                : "Enter at least one numeric Workshop ID.");
        }

        var metadata = await ResolveMetadataForPresetAsync(preset, ids, cancellationToken);
        var added = 0;
        foreach (var id in metadata.Count > 0 ? metadata.Keys : ids)
        {
            if (await AddWorkshopIdAsync(preset, id, isServerSide, isClientSide, isHeadlessClientSide, metadata, cancellationToken))
            {
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyPresetServersChangedAsync(preset.Id, cancellationToken);
        return added;
    }

    public async Task<int> ImportCollectionAsync(
        Guid presetId,
        string collectionIdOrUrl,
        bool isServerSide,
        bool isClientSide,
        CancellationToken cancellationToken,
        bool isHeadlessClientSide = false)
    {
        var preset = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");
        if (preset.GameDefinition?.UsesReforgerAddons == true)
        {
            throw new InvalidOperationException("Reforger add-ons use 16-character add-on IDs; Steam Workshop collection import is not supported for Reforger presets.");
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
            if (await AddWorkshopIdAsync(preset, id, isServerSide, isClientSide, isHeadlessClientSide, metadata, cancellationToken))
            {
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyPresetServersChangedAsync(preset.Id, cancellationToken);
        return added;
    }

    private async Task<ModPresetImportResult> CreateImportedPresetAsync(
        Guid gameDefinitionId,
        string name,
        IReadOnlyList<ImportedWorkshopMod> importedMods,
        CancellationToken cancellationToken)
    {
        if (!await dbContext.GameDefinitions.AnyAsync(x => x.Id == gameDefinitionId, cancellationToken))
        {
            throw new InvalidOperationException("The preset game definition is not available.");
        }

        var uniqueMods = importedMods
            .Where(x => !string.IsNullOrWhiteSpace(x.WorkshopId) && x.WorkshopId.All(char.IsDigit))
            .GroupBy(x => x.WorkshopId, StringComparer.Ordinal)
            .Select(x => x.First())
            .ToArray();

        if (uniqueMods.Length == 0)
        {
            throw new InvalidOperationException("No valid Workshop IDs were found in the preset.");
        }

        var preset = new ModPreset
        {
            GameDefinitionId = gameDefinitionId,
            Name = name
        };
        dbContext.ModPresets.Add(preset);

        var metadata = await ResolveMetadataAsync(uniqueMods.Select(x => x.WorkshopId).ToArray(), cancellationToken);
        var added = 0;
        var sortOrder = 0;
        foreach (var item in uniqueMods)
        {
            sortOrder += 10;
            if (await AddWorkshopIdAsync(
                    preset,
                    item.WorkshopId,
                    item.Title,
                    item.IsEnabled,
                    item.IsServerSide,
                    item.IsClientSide,
                    item.IsHeadlessClientSide,
                    sortOrder,
                    metadata,
                    cancellationToken))
            {
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new ModPresetImportResult(preset.Id, preset.Name, added, importedMods.Count - uniqueMods.Length);
    }

    public async Task ToggleAsync(Guid entryId, bool enabled, CancellationToken cancellationToken)
    {
        var entry = await dbContext.ModPresetEntries.FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");
        var presetId = entry.ModPresetId;
        entry.IsEnabled = enabled;
        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyPresetServersChangedAsync(presetId, cancellationToken);
    }

    public async Task RemoveEntryAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var entry = await dbContext.ModPresetEntries.FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");
        var presetId = entry.ModPresetId;
        dbContext.ModPresetEntries.Remove(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyPresetServersChangedAsync(presetId, cancellationToken);
    }

    public async Task AssignAsync(Guid presetId, IReadOnlyCollection<Guid> serverIds, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");
        var selectedServerIds = serverIds.Distinct().ToArray();
        var servers = await dbContext.GameServers
            .Where(x => selectedServerIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (servers.Count != selectedServerIds.Length)
        {
            throw new InvalidOperationException("One or more selected servers were not found.");
        }

        if (servers.Any(x => x.GameDefinitionId != preset.GameDefinitionId))
        {
            throw new InvalidOperationException("A preset can only be assigned to servers for the same game branch and Steam Workshop app. DayZ Stable and DayZ Experimental use separate Workshop apps.");
        }

        var existing = await dbContext.ServerModAssignments
            .Where(x => x.ModPresetId == preset.Id || selectedServerIds.Contains(x.GameServerId))
            .ToListAsync(cancellationToken);
        var affectedServerIds = existing
            .Select(x => x.GameServerId)
            .Concat(selectedServerIds)
            .Distinct()
            .ToArray();
        dbContext.ServerModAssignments.RemoveRange(existing);

        foreach (var serverId in selectedServerIds)
        {
            dbContext.ServerModAssignments.Add(new ServerModAssignment
            {
                GameServerId = serverId,
                ModPresetId = preset.Id
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await SyncKeysAndNotifyServersChangedAsync(affectedServerIds, cancellationToken);
    }

    private async Task<bool> AddWorkshopIdAsync(
        ModPreset preset,
        string workshopId,
        bool isServerSide,
        bool isClientSide,
        bool isHeadlessClientSide,
        IReadOnlyDictionary<string, WorkshopFileMetadata> metadata,
        CancellationToken cancellationToken)
        => await AddWorkshopIdAsync(
            preset,
            workshopId,
            title: null,
            isEnabled: true,
            isServerSide,
            isClientSide,
            isHeadlessClientSide,
            sortOrder: null,
            metadata,
            cancellationToken);

    private async Task<bool> AddWorkshopIdAsync(
        ModPreset preset,
        string workshopId,
        string? title,
        bool isEnabled,
        bool isServerSide,
        bool isClientSide,
        bool isHeadlessClientSide,
        int? sortOrder,
        IReadOnlyDictionary<string, WorkshopFileMetadata> metadata,
        CancellationToken cancellationToken)
    {
        var usesReforgerAddons = preset.GameDefinition?.UsesReforgerAddons
            ?? await dbContext.GameDefinitions
                .Where(x => x.Id == preset.GameDefinitionId)
                .Select(x => x.UsesReforgerAddons)
                .FirstOrDefaultAsync(cancellationToken);

        workshopId = NormalizeWorkshopId(workshopId, usesReforgerAddons);

        var mod = await dbContext.WorkshopMods.FirstOrDefaultAsync(
            x => x.GameDefinitionId == preset.GameDefinitionId && x.WorkshopId == workshopId,
            cancellationToken);
        var resolvedTitle = ResolveTitle(workshopId, title, metadata);

        if (mod is null)
        {
            mod = new WorkshopMod
            {
                GameDefinitionId = preset.GameDefinitionId,
                WorkshopId = workshopId,
                Title = resolvedTitle,
                InstalledSizeBytes = metadata.TryGetValue(workshopId, out var createdItem) ? createdItem.FileSizeBytes ?? 0 : 0,
                RemoteUpdatedAt = metadata.TryGetValue(workshopId, out var createdRemoteItem) ? createdRemoteItem.UpdatedAt : null,
                RemoteVersion = metadata.TryGetValue(workshopId, out var createdVersionItem) ? createdVersionItem.Version : null,
                IsServerSide = isServerSide,
                IsClientSide = isClientSide
            };
            dbContext.WorkshopMods.Add(mod);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(mod.Title)
                || string.Equals(mod.Title, workshopId, StringComparison.Ordinal)
                || string.Equals(mod.Title, $"Workshop {workshopId}", StringComparison.Ordinal))
            {
                mod.Title = resolvedTitle;
            }

            if (metadata.TryGetValue(workshopId, out var item))
            {
                mod.InstalledSizeBytes = item.FileSizeBytes ?? mod.InstalledSizeBytes;
                mod.RemoteUpdatedAt = item.UpdatedAt ?? mod.RemoteUpdatedAt;
                mod.RemoteVersion = item.Version ?? mod.RemoteVersion;
            }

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
            SortOrder = sortOrder ?? nextSort + 10,
            IsEnabled = isEnabled,
            IsServerSide = isServerSide,
            IsHeadlessClientSide = isHeadlessClientSide
        });
        return true;
    }

    public async Task<int> CheckForUpdatesAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets
            .Include(x => x.GameDefinition)
            .Include(x => x.Entries)
                .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");
        if (preset.GameDefinition?.UsesReforgerAddons == true)
        {
            var metadata = await ResolveReforgerMetadataAsync(
                preset.Entries
                    .Select(x => x.WorkshopMod?.WorkshopId)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Cast<string>()
                    .ToArray(),
                cancellationToken);
            var changed = ApplyMetadata(
                preset.Entries.Select(x => x.WorkshopMod).Where(x => x is not null).Cast<WorkshopMod>().ToArray(),
                metadata);
            await dbContext.SaveChangesAsync(cancellationToken);
            await NotifyPresetServersChangedAsync(preset.Id, cancellationToken);
            return changed;
        }

        var refreshed = await RefreshMetadataAsync(
            preset.Entries.Select(x => x.WorkshopMod).Where(x => x is not null).Cast<WorkshopMod>().ToArray(),
            cancellationToken);
        await NotifyPresetServersChangedAsync(preset.Id, cancellationToken);
        return refreshed;
    }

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

    private async Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveMetadataForPresetAsync(
        ModPreset preset,
        IReadOnlyList<string> workshopIds,
        CancellationToken cancellationToken) =>
        preset.GameDefinition?.UsesReforgerAddons == true
            ? await ResolveReforgerMetadataAsync(workshopIds, cancellationToken)
            : await ResolveMetadataAsync(workshopIds, cancellationToken);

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

    private async Task SyncKeysAndNotifyPresetServersChangedAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var serverIds = await GetServerIdsForPresetAsync(presetId, cancellationToken);
        await SyncKeysAndNotifyServersChangedAsync(serverIds, cancellationToken);
    }

    private async Task SyncKeysAndNotifyServersChangedAsync(
        IReadOnlyCollection<Guid> serverIds,
        CancellationToken cancellationToken)
    {
        foreach (var serverId in serverIds)
        {
            await serverModService.SyncKeysAsync(serverId, cancellationToken);
        }

        await NotifyServersChangedAsync(serverIds, cancellationToken);
    }

    private async Task NotifyPresetServersChangedAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var serverIds = await GetServerIdsForPresetAsync(presetId, cancellationToken);
        await NotifyServersChangedAsync(serverIds, cancellationToken);
    }

    private async Task NotifyServersChangedAsync(
        IReadOnlyCollection<Guid> serverIds,
        CancellationToken cancellationToken)
    {
        foreach (var serverId in serverIds)
        {
            await realtimeNotifier.ServerChangedAsync(serverId, cancellationToken);
        }

        if (serverIds.Count > 0)
        {
            await realtimeNotifier.DashboardChangedAsync(cancellationToken);
        }
    }

    private async Task<IReadOnlyList<Guid>> GetServerIdsForPresetAsync(Guid presetId, CancellationToken cancellationToken) =>
        await dbContext.ServerModAssignments
            .Where(x => x.ModPresetId == presetId)
            .Select(x => x.GameServerId)
            .Distinct()
            .ToListAsync(cancellationToken);



}
