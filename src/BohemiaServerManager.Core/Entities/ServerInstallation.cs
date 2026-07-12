namespace BohemiaServerManager.Core.Entities;

public sealed class ServerInstallation : BaseEntity
{
    public Guid GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public string RootPath { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public string SteamLibraryPath { get; set; } = "";
    public string? InstalledBuildId { get; set; }
    public DateTimeOffset? LastValidatedAt { get; set; }
}
