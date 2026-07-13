using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ModPresetService(
    ApplicationDbContext dbContext,
    IWorkshopFileMetadataResolver metadataResolver,
    IWorkshopCollectionResolver collectionResolver)
{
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
                x.GameDefinition?.Name ?? "Unknown game",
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
            preset.GameDefinition?.Name ?? "Unknown game",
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
                IsServerSide = entry.IsServerSide
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return copy.Id;
    }

    public async Task DeleteAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        dbContext.ServerModAssignments.RemoveRange(dbContext.ServerModAssignments.Where(x => x.ModPresetId == preset.Id));
        dbContext.ModPresetEntries.RemoveRange(dbContext.ModPresetEntries.Where(x => x.ModPresetId == preset.Id));
        dbContext.ModPresets.Remove(preset);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> AddManyAsync(
        Guid presetId,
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

        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        var metadata = await ResolveMetadataAsync(ids, cancellationToken);
        var added = 0;
        foreach (var id in ids)
        {
            if (await AddWorkshopIdAsync(preset, id, isServerSide, isClientSide, metadata, cancellationToken))
            {
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return added;
    }

    public async Task<int> ImportCollectionAsync(
        Guid presetId,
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

        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");

        var metadata = await ResolveMetadataAsync(ids, cancellationToken);
        var added = 0;
        foreach (var id in ids)
        {
            if (await AddWorkshopIdAsync(preset, id, isServerSide, isClientSide, metadata, cancellationToken))
            {
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return added;
    }

    public async Task ToggleAsync(Guid entryId, bool enabled, CancellationToken cancellationToken)
    {
        var entry = await dbContext.ModPresetEntries.FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
            ?? throw new InvalidOperationException("Mod entry was not found.");
        entry.IsEnabled = enabled;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveEntryAsync(Guid entryId, CancellationToken cancellationToken)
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

    public async Task AssignAsync(Guid presetId, IReadOnlyCollection<Guid> serverIds, CancellationToken cancellationToken)
    {
        var preset = await dbContext.ModPresets.FirstOrDefaultAsync(x => x.Id == presetId, cancellationToken)
            ?? throw new InvalidOperationException("Mod preset was not found.");
        var servers = await dbContext.GameServers
            .Where(x => serverIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (servers.Count != serverIds.Count)
        {
            throw new InvalidOperationException("One or more selected servers were not found.");
        }

        if (servers.Any(x => x.GameDefinitionId != preset.GameDefinitionId))
        {
            throw new InvalidOperationException("A preset can only be assigned to servers for the same game.");
        }

        var existing = await dbContext.ServerModAssignments
            .Where(x => serverIds.Contains(x.GameServerId))
            .ToListAsync(cancellationToken);
        dbContext.ServerModAssignments.RemoveRange(existing);

        foreach (var serverId in serverIds.Distinct())
        {
            dbContext.ServerModAssignments.Add(new ServerModAssignment
            {
                GameServerId = serverId,
                ModPresetId = preset.Id
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<bool> AddWorkshopIdAsync(
        ModPreset preset,
        string workshopId,
        bool isServerSide,
        bool isClientSide,
        IReadOnlyDictionary<string, WorkshopFileMetadata> metadata,
        CancellationToken cancellationToken)
    {
        var mod = await dbContext.WorkshopMods.FirstOrDefaultAsync(
            x => x.GameDefinitionId == preset.GameDefinitionId && x.WorkshopId == workshopId,
            cancellationToken);
        var title = ResolveTitle(workshopId, metadata);

        if (mod is null)
        {
            mod = new WorkshopMod
            {
                GameDefinitionId = preset.GameDefinitionId,
                WorkshopId = workshopId,
                Title = title,
                InstalledSizeBytes = metadata.TryGetValue(workshopId, out var createdItem) ? createdItem.FileSizeBytes ?? 0 : 0,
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
                mod.Title = title;
            }

            if (metadata.TryGetValue(workshopId, out var item))
            {
                mod.InstalledSizeBytes = item.FileSizeBytes ?? mod.InstalledSizeBytes;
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
            SortOrder = nextSort + 10,
            IsEnabled = true,
            IsServerSide = isServerSide
        });
        return true;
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

    private static ServerModEntryModel ToModel(ModPresetEntry entry)
    {
        var mod = entry.WorkshopMod;
        var localPath = mod?.LocalPath ?? "";
        var localPathExists = !string.IsNullOrWhiteSpace(localPath) && Directory.Exists(localPath);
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
            string.IsNullOrWhiteSpace(localPath) ? WorkshopModUpdateState.NotDownloaded : localPathExists ? WorkshopModUpdateState.Current : WorkshopModUpdateState.Missing,
            mod?.LastUpdatedAt,
            null,
            null);
    }

    private static string CleanName(string name)
    {
        var cleanName = name.Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new InvalidOperationException("Preset name is required.");
        }

        return cleanName;
    }

    private static string ResolveTitle(string workshopId, IReadOnlyDictionary<string, WorkshopFileMetadata> metadata) =>
        metadata.TryGetValue(workshopId, out var item) && !string.IsNullOrWhiteSpace(item.Title)
            ? item.Title.Trim()
            : $"Workshop {workshopId}";

    private static IReadOnlyList<string> ExtractWorkshopIds(string value) =>
        Regex.Matches(value, @"\d{4,}", RegexOptions.CultureInvariant)
            .Select(x => x.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
}
