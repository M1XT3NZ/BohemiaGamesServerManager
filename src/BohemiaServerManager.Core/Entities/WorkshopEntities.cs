namespace BohemiaServerManager.Core.Entities;

public sealed class WorkshopMod : BaseEntity
{
    public Guid GameDefinitionId { get; set; }
    public GameDefinition? GameDefinition { get; set; }
    public string WorkshopId { get; set; } = "";
    public string Title { get; set; } = "";
    public string LocalPath { get; set; } = "";
    public long InstalledSizeBytes { get; set; }
    public DateTimeOffset? LastUpdatedAt { get; set; }
    public DateTimeOffset? RemoteUpdatedAt { get; set; }
    public string? RemoteVersion { get; set; }
    public bool IsServerSide { get; set; }
    public bool IsClientSide { get; set; } = true;
}

public sealed class ModPreset : BaseEntity
{
    public Guid GameDefinitionId { get; set; }
    public GameDefinition? GameDefinition { get; set; }
    public string Name { get; set; } = "";
    public ICollection<ModPresetEntry> Entries { get; set; } = [];
}

public sealed class ModPresetEntry : BaseEntity
{
    public Guid ModPresetId { get; set; }
    public ModPreset? ModPreset { get; set; }
    public Guid WorkshopModId { get; set; }
    public WorkshopMod? WorkshopMod { get; set; }
    public int SortOrder { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsServerSide { get; set; }
    public bool IsHeadlessClientSide { get; set; }
}

public sealed class ServerModAssignment : BaseEntity
{
    public Guid GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public Guid ModPresetId { get; set; }
    public ModPreset? ModPreset { get; set; }
}
