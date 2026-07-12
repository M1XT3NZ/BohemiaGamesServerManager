using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Entities;

public sealed class GameDefinition : BaseEntity
{
    public GameKind Kind { get; set; }
    public string Name { get; set; } = "";
    public ReleaseBranch Branch { get; set; }
    public int SteamServerAppId { get; set; }
    public int? SteamWorkshopAppId { get; set; }
    public string WindowsExecutable { get; set; } = "";
    public string LinuxExecutable { get; set; } = "";
    public string DefaultConfigurationFile { get; set; } = "";
    public string DefaultProfileDirectory { get; set; } = "";
    public string DefaultServerArgumentsJson { get; set; } = "[]";
    public bool SupportsAnonymousSteamLogin { get; set; } = true;
    public bool SupportsWorkshopMods { get; set; } = true;
    public bool UsesReforgerAddons { get; set; }
}
