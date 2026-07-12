using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Entities;

public sealed class LaunchParameter : BaseEntity
{
    public Guid GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public LaunchParameterKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string? Value { get; set; }
    public int SortOrder { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsSecret { get; set; }
}
