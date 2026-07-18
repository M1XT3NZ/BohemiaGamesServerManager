using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Entities;

public sealed class GameServer : BaseEntity
{
    public Guid ManagedHostId { get; set; }
    public ManagedHost? ManagedHost { get; set; }
    public Guid GameDefinitionId { get; set; }
    public GameDefinition? GameDefinition { get; set; }
    public string Name { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public string InstallationDirectory { get; set; } = "";
    public string SteamCmdDirectory { get; set; } = "";
    public string ProfileDirectory { get; set; } = "";
    public string ConfigurationDirectory { get; set; } = "";
    public string ConfigurationFileName { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public int Port { get; set; }
    public int QueryPort { get; set; }
    public int RconPort { get; set; }
    public int MaxPlayers { get; set; } = 32;
    public string? CpuAffinity { get; set; }
    public string? ProcessPriority { get; set; }
    public bool AutoRestart { get; set; }
    public bool AutoUpdate { get; set; }
    public ModKeySyncMode ModKeySyncMode { get; set; } = ModKeySyncMode.Copy;
    public string? CustomKeysDirectory { get; set; }
    public string StartupParameters { get; set; } = "";
    public string EnvironmentVariablesJson { get; set; } = "{}";
    public ServerRuntimeState RuntimeState { get; set; } = ServerRuntimeState.Stopped;
    public ServerUpdateStatus UpdateStatus { get; set; } = ServerUpdateStatus.Unknown;
    public int? LastKnownProcessId { get; set; }
    public string? InstalledBuildId { get; set; }
    public string? AvailableBuildId { get; set; }
    public string? CurrentMapOrMission { get; set; }
    public int CurrentPlayers { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? LastCrashAt { get; set; }
    public DateTimeOffset? LastCleanShutdownAt { get; set; }
    public DateTimeOffset? LastSuccessfulStartAt { get; set; }
    public ICollection<LaunchParameter> LaunchParameters { get; set; } = [];
    public ICollection<ServerModAssignment> ModAssignments { get; set; } = [];
    public ICollection<ServerMetric> Metrics { get; set; } = [];
    public ICollection<ServerEvent> Events { get; set; } = [];
}
