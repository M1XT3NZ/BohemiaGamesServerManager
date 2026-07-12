namespace BohemiaServerManager.Core.Entities;

public sealed class ManagedHost : BaseEntity
{
    public string Name { get; set; } = "";
    public string MachineName { get; set; } = "";
    public string OperatingSystem { get; set; } = "";
    public string Architecture { get; set; } = "";
    public bool IsLocal { get; set; }
    public bool IsOnline { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public string ApprovedRootPathsJson { get; set; } = "[]";
    public ICollection<GameServer> Servers { get; set; } = [];
}
