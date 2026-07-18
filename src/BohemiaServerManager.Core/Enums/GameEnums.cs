namespace BohemiaServerManager.Core.Enums;

public enum GameKind
{
    Arma3 = 1,
    ArmaReforger = 2,
    DayZ = 3,
    DayZExperimental = 4
}

public enum ReleaseBranch
{
    Stable = 1,
    Experimental = 2
}

public enum ServerRuntimeState
{
    Unknown = 0,
    Stopped = 1,
    Starting = 2,
    Running = 3,
    Stopping = 4,
    Updating = 5,
    Unresponsive = 6,
    Crashed = 7
}

public enum ServerUpdateStatus
{
    Unknown = 0,
    Current = 1,
    Pending = 2,
    Updating = 3,
    Failed = 4
}

public enum LaunchParameterKind
{
    Flag = 1,
    KeyValue = 2,
    Raw = 3
}

public enum ScheduledActionKind
{
    Start = 1,
    Stop = 2,
    Restart = 3,
    UpdateServer = 4,
    UpdateMods = 5,
    ValidateFiles = 6,
    CreateBackup = 7,
    DeleteOldBackups = 8,
    SendRestartWarning = 9,
    ExecuteCustomScript = 10
}

public enum TaskExecutionState
{
    Queued = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
    Skipped = 6
}

public enum OperationStageKind
{
    SteamLogin = 1,
    ServerFileUpdate = 2,
    WorkshopBatchUpdate = 3,
    KeySync = 4,
    ConfigValidation = 5,
    Restart = 6
}

public enum ProfileKind
{
    CompleteServer = 1,
    ModPreset = 2,
    LaunchParameters = 3,
    Network = 4,
    Performance = 5,
    RestartPolicy = 6,
    BackupPolicy = 7,
    UpdatePolicy = 8,
    Logging = 9
}

public enum ModKeySyncMode
{
    Copy = 1,
    SymbolicLink = 2,
    WindowsDirectoryJunction = 3,
    DirectFolderReference = 4
}

public enum NotificationProviderKind
{
    DiscordWebhook = 1,
    GenericWebhook = 2,
    SmtpEmail = 3
}
