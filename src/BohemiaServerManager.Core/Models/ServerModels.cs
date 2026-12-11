using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Models;

public sealed record ServerCreateRequest(
    GameKind GameKind,
    ReleaseBranch Branch,
    string Name,
    string InstallationDirectory,
    string SteamCmdDirectory,
    string ProfileName,
    string ProfileDirectory,
    string ConfigurationDirectory,
    int Port,
    int QueryPort,
    int RconPort,
    string? Password,
    string? AdminPassword,
    int MaxPlayers,
    string? CpuAffinity,
    string? ProcessPriority,
    bool AutoRestart,
    bool AutoUpdate,
    string StartupParameters,
    IReadOnlyDictionary<string, string> EnvironmentVariables);

public sealed record ServerSettingsUpdateRequest(
    string Name,
    string ProfileName,
    string InstallationDirectory,
    string SteamCmdDirectory,
    string ProfileDirectory,
    string ConfigurationDirectory,
    int Port,
    int QueryPort,
    int RconPort,
    int MaxPlayers,
    string? CpuAffinity,
    string? ProcessPriority,
    bool AutoRestart,
    bool AutoUpdate,
    ModKeySyncMode ModKeySyncMode,
    string? CustomKeysDirectory,
    string StartupParameters,
    bool CreateMissingDirectories);

public sealed record DashboardSnapshot(
    int TotalServers,
    int RunningServers,
    int StoppedServers,
    int UpdatingServers,
    int PendingUpdates,
    int PlayersOnline,
    double CpuPercent,
    double MemoryPercent,
    double DiskPercent,
    IReadOnlyList<ServerCardModel> Servers,
    IReadOnlyList<string> RecentEvents);

public sealed record ServerCardModel(
    Guid Id,
    string Name,
    string Game,
    ReleaseBranch Branch,
    ServerRuntimeState RuntimeState,
    int PlayerCount,
    int MaxPlayers,
    string? CurrentMapOrMission,
    int? ProcessId,
    double CpuPercent,
    long MemoryBytes,
    TimeSpan? Uptime,
    string? InstalledBuild,
    string? AvailableBuild,
    int ModCount,
    ServerUpdateStatus UpdateStatus,
    bool RestartPending);

public sealed record ProcessStartRequest(
    Guid ServerId,
    string ExecutablePath,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    string? CpuAffinity,
    string? Priority,
    IReadOnlyList<string>? LogDirectories = null);

public sealed record ProcessSnapshot(
    int ProcessId,
    bool IsRunning,
    double CpuPercent,
    long MemoryBytes,
    int ThreadCount,
    DateTimeOffset? StartedAt,
    int? ExitCode);

public sealed record ServerQueryResult(
    bool Responding,
    int? PlayerCount,
    int? MaxPlayers,
    string? MapOrMission,
    string? ServerName);

public sealed record SteamCmdOperationRequest(
    Guid ServerId,
    string SteamCmdDirectory,
    int AppId,
    string InstallationDirectory,
    string? BetaBranch,
    bool ValidateFiles,
    string LoginName,
    string? Password,
    string? SteamGuardCode,
    IReadOnlyList<string> AdditionalArguments,
    bool PreferCachedLogin = false);

public sealed record SteamCmdWorkshopRequest(
    Guid ServerId,
    string SteamCmdDirectory,
    int WorkshopAppId,
    string WorkshopId,
    string DownloadDirectory,
    string LoginName,
    string? Password,
    string? SteamGuardCode,
    IReadOnlyList<string> AdditionalArguments,
    bool PreferCachedLogin = false);

public sealed record SteamCmdWorkshopBatchRequest(
    Guid ServerId,
    string SteamCmdDirectory,
    int WorkshopAppId,
    IReadOnlyList<string> WorkshopIds,
    string DownloadDirectory,
    string LoginName,
    string? Password,
    string? SteamGuardCode,
    IReadOnlyList<string> AdditionalArguments,
    bool PreferCachedLogin = false);

public sealed record SteamCmdLoginTestRequest(
    string SteamCmdDirectory,
    string LoginName,
    string? Password,
    string? SteamGuardCode,
    Func<CancellationToken, Task<string?>>? SteamGuardCodeProvider = null);

public sealed record SteamCmdOutput(DateTimeOffset Timestamp, string Line, bool IsError);

public sealed record SteamCmdResult(bool Succeeded, int ExitCode, string Summary, string? BuildId);

public sealed record SteamSessionStatus(string LoginName, string? SteamCmdDirectory, DateTimeOffset? ValidatedAt);

public sealed record SteamCmdRetrySettings(int MaximumAttempts, int RetryDelaySeconds)
{
    public static SteamCmdRetrySettings Default { get; } = new(3, 2);

    public int NormalizedMaximumAttempts => Math.Clamp(MaximumAttempts, 1, 10);
    public int NormalizedRetryDelaySeconds => Math.Clamp(RetryDelaySeconds, 0, 300);
}

public sealed record SteamCmdProgress(string State, int? Percent);

public sealed class ScheduledTaskEditModel
{
    public Guid? GameServerId { get; set; }
    public string Name { get; set; } = "";
    public ScheduledActionKind ActionKind { get; set; } = ScheduledActionKind.Restart;
    public string CronExpression { get; set; } = "0 4 * * *";
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public bool IsEnabled { get; set; } = true;
}

public enum SteamCmdFailureKind
{
    None = 0,
    SteamGuardRequired = 1,
    InvalidCredentials = 2,
    AccessDenied = 3,
    WorkshopItemUnavailable = 4,
    Network = 5,
    DiskSpace = 6,
    Permission = 7,
    ProcessStart = 8,
    BootstrapUpdate = 9,
    Unknown = 99
}

public sealed record SteamCmdFailure(
    SteamCmdFailureKind Kind,
    string Message,
    bool Retryable,
    string? WorkshopId = null);

public sealed record ServerReadinessItem(string Name, bool IsReady, string Message);

public sealed record ServerLogFileModel(
    string FullPath,
    string DisplayPath,
    long SizeBytes,
    DateTimeOffset LastWriteTime);

public sealed record ServerLogRetentionSettings(int RetentionDays, long MaximumRetainedBytes)
{
    public static ServerLogRetentionSettings Default { get; } = new(14, 512L * 1024 * 1024);

    public int NormalizedRetentionDays => Math.Clamp(RetentionDays, 1, 3650);
    public long NormalizedMaximumRetainedBytes => Math.Clamp(MaximumRetainedBytes, 16L * 1024 * 1024, 1024L * 1024 * 1024 * 1024);
}

public sealed record ServerLogCleanupResult(int DeletedFiles, long DeletedBytes);

public sealed record DiscordNotificationSettings(
    bool Enabled,
    string WebhookUrl,
    string Username,
    string? AvatarUrl)
{
    public static DiscordNotificationSettings Default { get; } = new(false, "", "Bohemia Server Manager", null);
}

public sealed record NotificationTestResult(bool Succeeded, string Message);

public sealed record ConfigurationRevisionModel(
    Guid Id,
    int RevisionNumber,
    DateTimeOffset CreatedAt,
    string ChangeSummary);

public sealed record ConfigurationValidationResult(bool IsValid, IReadOnlyList<string> Errors);

public sealed record ConfigurationCommonModel(
    string ServerName,
    string? Password,
    string? AdminPassword,
    int MaxPlayers,
    int Port,
    int QueryPort,
    int RconPort);

public sealed record Arma3ConfigurationModel(
    string ServerName,
    string? Password,
    string? AdminPassword,
    string? ServerCommandPassword,
    int MaxPlayers,
    bool Persistent,
    bool BattleEye,
    int VerifySignatures,
    int AllowedFilePatching,
    bool KickDuplicate,
    bool Loopback,
    bool Upnp,
    bool DrawingInMap,
    bool DisableRemoteSensors,
    bool Netlog,
    bool StatisticsEnabled,
    int VoteMissionPlayers,
    double VoteThreshold,
    int VotingTimeout,
    int RoleTimeout,
    int BriefingTimeout,
    int DebriefingTimeout,
    int LobbyIdleTimeout,
    bool VonEnabled,
    int VonCodecQuality,
    string MotdText,
    int MotdInterval,
    string Difficulty,
    string MissionTemplate,
    string MissionWhitelistCsv,
    string AdminsCsv,
    string HeadlessClientsCsv,
    string LocalClientsCsv,
    int MaxPing,
    int MaxDesync,
    int MaxPacketLoss,
    int DisconnectTimeout,
    string AllowedLoadFileExtensionsCsv,
    string AllowedPreprocessFileExtensionsCsv,
    string AllowedHtmlLoadExtensionsCsv,
    string AllowedHtmlLoadUrisCsv,
    string FilePatchingExceptionsCsv,
    string MissionClassName = "Mission1",
    string MissionParameters = "",
    IReadOnlyList<Arma3MissionConfigurationModel>? Missions = null,
    Arma3DifficultyProfileModel? DifficultyProfile = null);

public sealed record Arma3MissionConfigurationModel(
    string ClassName,
    string Template,
    string Difficulty,
    string Parameters);

public sealed record Arma3DifficultyProfileModel(
    bool ManageProfileDifficulty,
    int AiLevelPreset,
    double SkillAI,
    double PrecisionAI,
    bool ReducedDamage,
    bool GroupIndicators,
    bool FriendlyTags,
    bool EnemyTags,
    bool DetectedMines,
    bool Commands,
    bool Waypoints,
    bool WeaponInfo,
    bool StanceIndicator,
    bool StaminaBar,
    bool WeaponCrosshair,
    bool VisionAid,
    bool ThirdPersonView,
    bool CameraShake,
    bool ScoreTable,
    bool DeathMessages,
    bool VonID,
    bool MapContent,
    bool AutoReport,
    bool MultipleSaves);

public sealed record DayZConfigurationModel(
    string ServerName,
    string? Password,
    string? AdminPassword,
    int MaxPlayers,
    string ProfileDirectory,
    string MissionDirectory,
    string EconomyCorePath,
    int QueryPort,
    bool BattleEyeEnabled,
    string BattleEyeConfigPath,
    string? RconPassword,
    int RconPort,
    bool RestrictRcon,
    int MaxPing,
    int VerifySignatures,
    bool ForceSameBuild,
    bool VonEnabled,
    int VonCodecQuality,
    bool ThirdPersonEnabled,
    bool CrosshairEnabled,
    string ServerTime,
    double ServerTimeAcceleration,
    double ServerNightTimeAcceleration,
    bool ServerTimePersistent,
    int LoginQueueConcurrentPlayers,
    int LoginQueueMaxPlayers,
    int InstanceId,
    bool StorageAutoFix,
    string MissionTemplate);

public sealed record ReforgerConfigurationModel(
    string ServerName,
    string? Password,
    string? AdminPassword,
    int MaxPlayers,
    string BindAddress,
    int BindPort,
    string PublicAddress,
    int PublicPort,
    string QueryAddress,
    int QueryPort,
    string RconAddress,
    int RconPort,
    int RconMaxClients,
    string ScenarioId,
    bool Visible,
    string SupportedPlatformsCsv);

public sealed record GameConfigurationFormModel(
    GameKind GameKind,
    Arma3ConfigurationModel? Arma3,
    DayZConfigurationModel? DayZ,
    ReforgerConfigurationModel? Reforger);

public sealed record ServerModPresetModel(
    Guid PresetId,
    string PresetName,
    IReadOnlyList<ServerModEntryModel> Entries);

public sealed record ServerModEntryModel(
    Guid EntryId,
    Guid WorkshopModId,
    string WorkshopId,
    string Title,
    string LocalPath,
    int SortOrder,
    bool IsEnabled,
    bool IsServerSide,
    bool IsHeadlessClientSide,
    bool IsClientSide,
    bool LocalPathExists,
    WorkshopModUpdateState UpdateState,
    DateTimeOffset? LastUpdatedAt,
    DateTimeOffset? RemoteUpdatedAt,
    string? LastUpdateMessage,
    DateTimeOffset? LastUpdateEventAt);

public sealed record WorkshopCollectionPreviewModel(
    string CollectionIdOrUrl,
    int TotalItems,
    int NewItems,
    int DuplicateItems,
    IReadOnlyList<WorkshopCollectionPreviewItemModel> Items);

public sealed record WorkshopCollectionPreviewItemModel(
    int SortOrder,
    string WorkshopId,
    bool IsAlreadyAssigned,
    bool IsDuplicateInCollection);

public sealed record WorkshopFileMetadata(
    string WorkshopId,
    string Title,
    long? FileSizeBytes,
    DateTimeOffset? UpdatedAt,
    string? Version = null);

public sealed record ReforgerWorkshopAssetModel(
    string AddonId,
    string Name,
    string? Version,
    long? FileSizeBytes,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<string> DependencyIds,
    IReadOnlyList<ReforgerScenarioPresetModel> Scenarios);

public sealed record ReforgerWorkshopSearchModel(
    string Search,
    int Page,
    int TotalCount,
    IReadOnlyList<ReforgerWorkshopSearchResultModel> Results);

public sealed record ReforgerWorkshopSearchResultModel(
    string AddonId,
    string Name,
    string Summary,
    string? Author,
    string? Version,
    long? FileSizeBytes,
    string? GameVersion,
    int SubscriberCount,
    int RatingCount,
    double? AverageRating,
    IReadOnlyList<string> Tags,
    string? PreviewImageUrl);

public enum SteamWorkshopSort
{
    Relevance,
    Trending,
    MostSubscribed,
    RecentlyUpdated,
    Newest
}

public sealed record SteamWorkshopSearchModel(
    string Search,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<SteamWorkshopSearchResultModel> Results);

public sealed record SteamWorkshopSearchResultModel(
    string WorkshopId,
    string Title,
    string Summary,
    long? FileSizeBytes,
    int SubscriberCount,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<string> Tags,
    string? PreviewImageUrl);

public sealed record ReforgerScenarioPresetModel(
    string AddonId,
    string AddonName,
    string ScenarioId,
    string Name,
    string? GameMode,
    int? PlayerCount);

public sealed record ModPresetSummaryModel(
    Guid Id,
    Guid GameDefinitionId,
    string Name,
    string GameName,
    int EntryCount,
    int AssignedServerCount);

public sealed record ModPresetDetailModel(
    Guid Id,
    Guid GameDefinitionId,
    string Name,
    string GameName,
    IReadOnlyList<ServerModEntryModel> Entries,
    IReadOnlyList<ModPresetServerAssignmentModel> Servers);

public sealed record ModPresetServerAssignmentModel(
    Guid ServerId,
    string ServerName,
    bool IsAssigned);

public sealed record ModPresetImportResult(
    Guid PresetId,
    string PresetName,
    int ImportedMods,
    int SkippedDuplicateMods);

public sealed record ModPresetExportModel(
    string Format,
    int Version,
    string Name,
    GameKind GameKind,
    ReleaseBranch Branch,
    IReadOnlyList<ModPresetExportEntryModel> Mods);

public sealed record ModPresetExportEntryModel(
    string WorkshopId,
    string Title,
    int SortOrder,
    bool IsEnabled,
    bool IsServerSide,
    bool IsHeadlessClientSide,
    bool IsClientSide);

public enum WorkshopModUpdateState
{
    NotDownloaded = 0,
    Current = 1,
    Missing = 2,
    Failed = 3,
    UpdateAvailable = 4
}
