using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Entities;

public sealed class ScheduledTask : BaseEntity
{
    public Guid? GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public string Name { get; set; } = "";
    public ScheduledActionKind ActionKind { get; set; }
    public string CronExpression { get; set; } = "";
    public string TimeZoneId { get; set; } = TimeZoneInfo.Utc.Id;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public string LastResult { get; set; } = "";
    public string OptionsJson { get; set; } = "{}";
}

public sealed class TaskExecution : BaseEntity
{
    public Guid? ScheduledTaskId { get; set; }
    public ScheduledTask? ScheduledTask { get; set; }
    public Guid? GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public ScheduledActionKind ActionKind { get; set; }
    public TaskExecutionState State { get; set; } = TaskExecutionState.Queued;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public string ResultMessage { get; set; } = "";
    public ICollection<TaskExecutionStage> Stages { get; set; } = [];
    public ICollection<TaskExecutionLogEntry> Logs { get; set; } = [];
}

public sealed class TaskExecutionStage : BaseEntity
{
    public Guid TaskExecutionId { get; set; }
    public TaskExecution? TaskExecution { get; set; }
    public OperationStageKind StageKind { get; set; }
    public TaskExecutionState State { get; set; } = TaskExecutionState.Queued;
    public int SortOrder { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string Message { get; set; } = "";
    public string FailureMessage { get; set; } = "";
    public string RetryAction { get; set; } = "";
}

public sealed class TaskExecutionLogEntry : BaseEntity
{
    public Guid TaskExecutionId { get; set; }
    public TaskExecution? TaskExecution { get; set; }
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public int Sequence { get; set; }
    public bool IsError { get; set; }
    public string Line { get; set; } = "";
    public string ProgressState { get; set; } = "";
    public int? ProgressPercent { get; set; }
}

public sealed class BackupDefinition : BaseEntity
{
    public Guid GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public string Name { get; set; } = "";
    public string IncludedPathsJson { get; set; } = "[]";
    public int RetentionDays { get; set; } = 14;
    public long MaximumBytes { get; set; }
    public bool Compress { get; set; } = true;
}

public sealed class BackupRecord : BaseEntity
{
    public Guid BackupDefinitionId { get; set; }
    public BackupDefinition? BackupDefinition { get; set; }
    public string ArchivePath { get; set; } = "";
    public long SizeBytes { get; set; }
    public bool Verified { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class ServerProcessRecord : BaseEntity
{
    public Guid GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public int ProcessId { get; set; }
    public string ExecutablePath { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string CommandLineSignature { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? ExitedAt { get; set; }
    public int? ExitCode { get; set; }
}

public sealed class ServerMetric : BaseEntity
{
    public Guid GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public DateTimeOffset ObservedAt { get; set; } = DateTimeOffset.UtcNow;
    public double CpuPercent { get; set; }
    public long MemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public long DiskUsedBytes { get; set; }
    public int PlayerCount { get; set; }
    public bool QueryResponding { get; set; }
    public bool RconResponding { get; set; }
}

public sealed class ServerEvent : BaseEntity
{
    public Guid? GameServerId { get; set; }
    public GameServer? GameServer { get; set; }
    public string EventType { get; set; } = "";
    public string Message { get; set; } = "";
    public string Severity { get; set; } = "Information";
}

public sealed class NotificationProvider : BaseEntity
{
    public NotificationProviderKind Kind { get; set; }
    public string Name { get; set; } = "";
    public bool IsEnabled { get; set; }
    public string SettingsJson { get; set; } = "{}";
}

public sealed class AuditLogEntry : BaseEntity
{
    public string? UserId { get; set; }
    public string UserName { get; set; } = "";
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Result { get; set; } = "";
    public string? PreviousValueJson { get; set; }
    public string? NewValueJson { get; set; }
    public string IpAddress { get; set; } = "";
}

public sealed class ApplicationSetting : BaseEntity
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public bool IsSecretReference { get; set; }
}
