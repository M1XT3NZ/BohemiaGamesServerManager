using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerModService(ApplicationDbContext dbContext)
{
    public async Task<ServerModPresetModel> GetAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var preset = await EnsurePresetAsync(serverId, cancellationToken);
        await dbContext.Entry(preset)
            .Collection(x => x.Entries)
            .Query()
            .Include(x => x.WorkshopMod)
            .LoadAsync(cancellationToken);

        return new ServerModPresetModel(
            preset.Id,
            preset.Name,
            preset.Entries
                .OrderBy(x => x.SortOrder)
                .Select(x => new ServerModEntryModel(
                    x.Id,
                    x.WorkshopModId,
                    x.WorkshopMod?.WorkshopId ?? "",
                    x.WorkshopMod?.Title ?? "",
                    x.WorkshopMod?.LocalPath ?? "",
                    x.SortOrder,
                    x.IsEnabled,
                    x.IsServerSide,
                    x.WorkshopMod?.IsClientSide ?? true,
                    !string.IsNullOrWhiteSpace(x.WorkshopMod?.LocalPath) && Directory.Exists(x.WorkshopMod.LocalPath)))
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
            return;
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

    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers.FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");
}
