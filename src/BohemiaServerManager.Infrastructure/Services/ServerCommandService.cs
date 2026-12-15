using System.Text.Json;
using System.Text.Json.Nodes;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerCommandService(
    ApplicationDbContext dbContext,
    IProcessManager processManager,
    ISteamCmdService steamCmdService,
    ISteamCredentialStore steamCredentialStore,
    IGameServerProviderRegistry providerRegistry,
    IOperationLockManager locks,
    IAuditWriter auditWriter,
    ISteamCmdConsoleBuffer steamCmdConsoleBuffer,
    IRealtimeNotifier realtimeNotifier,
    UpdateOperationCoordinator updateCoordinator,
    OperationTimelineService operationTimeline,
    ApplicationSettingsService applicationSettings,
    NotificationService? notificationService = null) : IServerCommandService
{
    public async Task StartAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "start", cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        if (server.RuntimeState is ServerRuntimeState.Running or ServerRuntimeState.Starting)
        {
            return;
        }

        var provider = providerRegistry.GetProvider(server.GameDefinition!.Kind);
        var executablePath = ResolveExecutable(server, provider);
        var workingDirectory = string.IsNullOrWhiteSpace(server.WorkingDirectory) ? server.InstallationDirectory : server.WorkingDirectory;
        var configurationPath = Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);
        var validationError = ValidateStartInputs(executablePath, workingDirectory, configurationPath);
        if (validationError is not null)
        {
            server.RuntimeState = ServerRuntimeState.Stopped;
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "StartRejected",
                Severity = "Warning",
                Message = validationError
            });
            await auditWriter.WriteAsync(userId, "StartServer", server.Name, "Failed", cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
            throw new InvalidOperationException(validationError);
        }

        if (server.GameDefinition.UsesReforgerAddons)
        {
            await SyncReforgerAddonPresetAsync(server, configurationPath, cancellationToken);
        }

        if (server.GameDefinition.Kind is GameKind.DayZ or GameKind.DayZExperimental
            && !string.IsNullOrWhiteSpace(server.ProfileDirectory))
        {
            RestoreDayZBattleEyeConfig(server);
        }

        server.RuntimeState = ServerRuntimeState.Starting;
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);

        var arguments = provider.BuildArguments(server, server.LaunchParameters.OrderBy(x => x.SortOrder).ToArray());
        var env = JsonSerializer.Deserialize<Dictionary<string, string>>(server.EnvironmentVariablesJson) ?? [];

        try
        {
            var snapshot = await processManager.StartAsync(new ProcessStartRequest(
                server.Id,
                executablePath,
                workingDirectory,
                arguments,
                env,
                server.CpuAffinity,
                server.ProcessPriority,
                GetLogDirectories(server, workingDirectory)), cancellationToken);

            server.RuntimeState = ServerRuntimeState.Running;
            server.ExecutablePath = executablePath;
            server.WorkingDirectory = workingDirectory;
            server.LastKnownProcessId = snapshot.ProcessId;
            server.StartedAt = DateTimeOffset.UtcNow;
            server.LastSuccessfulStartAt = DateTimeOffset.UtcNow;
            dbContext.ServerProcessRecords.Add(new ServerProcessRecord
            {
                GameServerId = server.Id,
                ProcessId = snapshot.ProcessId,
                ExecutablePath = executablePath,
                WorkingDirectory = workingDirectory,
                CommandLineSignature = string.Join(' ', arguments),
                StartedAt = DateTimeOffset.UtcNow
            });
            await auditWriter.WriteAsync(userId, "StartServer", server.Name, "Succeeded", cancellationToken);
        }
        catch (Exception ex)
        {
            server.RuntimeState = ServerRuntimeState.Stopped;
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "StartFailed",
                Severity = "Error",
                Message = ex.Message
            });
            await auditWriter.WriteAsync(userId, "StartServer", server.Name, "Failed", cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
            throw;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
    }

    public async Task StopAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "stop", cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        if (server.RuntimeState == ServerRuntimeState.Stopped)
        {
            return;
        }

        server.RuntimeState = ServerRuntimeState.Stopping;
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);

        await processManager.StopAsync(server.Id, TimeSpan.FromSeconds(20), cancellationToken);
        server.RuntimeState = ServerRuntimeState.Stopped;
        server.LastKnownProcessId = null;
        server.StartedAt = null;
        server.LastCleanShutdownAt = DateTimeOffset.UtcNow;
        await auditWriter.WriteAsync(userId, "StopServer", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
    }

    public async Task RestartAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        await StopAsync(serverId, userId, cancellationToken);
        await StartAsync(serverId, userId, cancellationToken);
    }

    public async Task UpdateAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        var serverLock = await locks.AcquireServerLockAsync(serverId, "update", cancellationToken);
        var lockReleased = false;
        var operationToken = updateCoordinator.Begin(serverId);
        var server = await LoadServerAsync(serverId, cancellationToken);
        var provider = providerRegistry.GetProvider(server.GameDefinition!.Kind);
        var wasRunning = server.RuntimeState == ServerRuntimeState.Running;
        TaskExecution? execution = null;

        try
        {
            if (wasRunning)
            {
                await processManager.StopAsync(server.Id, TimeSpan.FromSeconds(30), operationToken);
            }

            server.RuntimeState = ServerRuntimeState.Updating;
            server.UpdateStatus = ServerUpdateStatus.Updating;
            execution = await operationTimeline.CreateAsync(
                server.Id,
                ScheduledActionKind.UpdateServer,
                "Server update queued.",
                CancellationToken.None);
            await operationTimeline.SkipStageAsync(execution.Id, OperationStageKind.WorkshopBatchUpdate, "No Workshop update requested.", CancellationToken.None);
            await operationTimeline.SkipStageAsync(execution.Id, OperationStageKind.KeySync, "No key sync requested.", CancellationToken.None);
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "UpdateStarted",
                Severity = "Information",
                Message = "Server update started."
            });
            await dbContext.SaveChangesAsync(CancellationToken.None);
            await realtimeNotifier.ServerChangedAsync(server.Id, CancellationToken.None);

            await operationTimeline.StartStageAsync(execution.Id, OperationStageKind.SteamLogin, "Preparing SteamCMD login.", CancellationToken.None);
            var steamCredentials = await steamCredentialStore.GetAsync(CancellationToken.None);
            var steamGuardCode = await steamCredentialStore.ConsumeSteamGuardCodeAsync(CancellationToken.None);
            var steamSession = await steamCredentialStore.GetSessionStatusAsync(CancellationToken.None);
            var preferCachedLogin = ShouldUseCachedSteamLogin(steamCredentials, steamGuardCode, steamSession, server.SteamCmdDirectory);
            await operationTimeline.CompleteStageAsync(
                execution.Id,
                OperationStageKind.SteamLogin,
                preferCachedLogin ? "Using cached Steam login." : $"Using Steam login {steamCredentials.LoginName}.",
                CancellationToken.None);
            var request = new SteamCmdOperationRequest(
                server.Id,
                server.SteamCmdDirectory,
                server.GameDefinition.SteamServerAppId,
                server.InstallationDirectory,
                provider.GetBetaBranch(server.GameDefinition),
                ValidateFiles: true,
                LoginName: steamCredentials.LoginName,
                Password: steamCredentials.Password,
                SteamGuardCode: steamGuardCode,
                AdditionalArguments: [],
                PreferCachedLogin: preferCachedLogin);

            var failed = false;
            var steamGuardRequired = false;
            SteamCmdFailure? steamCmdFailure = null;
            var retrySettings = await applicationSettings.GetSteamCmdRetrySettingsAsync(CancellationToken.None);
            for (var attempt = 1; attempt <= retrySettings.NormalizedMaximumAttempts; attempt++)
            {
                failed = false;
                steamCmdFailure = null;
                var updateConfirmed = false;
                await operationTimeline.StartStageAsync(
                    execution.Id,
                    OperationStageKind.ServerFileUpdate,
                    SteamCmdRetryPolicy.GetAttemptMessage("Updating server files with SteamCMD.", attempt, retrySettings),
                    CancellationToken.None);

                await foreach (var output in steamCmdService.InstallOrUpdateAsync(request, operationToken))
                {
                    steamCmdConsoleBuffer.Append(server.Id, output.Line, output.IsError);
                    await realtimeNotifier.ConsoleLineAsync(server.Id, output, CancellationToken.None);
                    await operationTimeline.AppendOutputAsync(execution.Id, output.Line, output.IsError, SteamCmdProgressParser.Parse(output.Line), CancellationToken.None);
                    updateConfirmed |= IsAppUpdateConfirmed(output.Line, server.GameDefinition.SteamServerAppId);
                    var failure = SteamCmdOutputClassifier.Classify(output.Line);
                    if (failure is not null && failure.Kind != SteamCmdFailureKind.SteamGuardRequired)
                    {
                        steamCmdFailure ??= failure;
                    }

                    if (failure?.Kind == SteamCmdFailureKind.SteamGuardRequired)
                    {
                        steamGuardRequired = true;
                        execution.ResultMessage = failure.Message;
                        dbContext.ServerEvents.Add(new ServerEvent
                        {
                            GameServerId = server.Id,
                            EventType = "SteamGuardRequired",
                            Severity = "Warning",
                            Message = execution.ResultMessage
                        });
                        await steamCredentialStore.InvalidateSessionAsync(CancellationToken.None);
                        await dbContext.SaveChangesAsync(CancellationToken.None);
                        if (notificationService is not null)
                        {
                            await notificationService.NotifyServerEventAsync(
                                server.Name,
                                "SteamGuardRequired",
                                "Warning",
                                execution.ResultMessage,
                                CancellationToken.None);
                        }

                        await operationTimeline.CompleteStageAsync(execution.Id, OperationStageKind.SteamLogin, execution.ResultMessage, CancellationToken.None);
                        await realtimeNotifier.ServerChangedAsync(server.Id, CancellationToken.None);
                    }

                    failed |= output.IsError
                        && (failure?.Kind is not SteamCmdFailureKind.SteamGuardRequired)
                        && (failure is not null
                            || output.Line.Contains("failed", StringComparison.OrdinalIgnoreCase)
                            || output.Line.Contains("exited with code", StringComparison.OrdinalIgnoreCase));
                }

                // Exit code 0 alone proves nothing: SteamCMD also exits cleanly after a failed login.
                // Only its own success line confirms the files are installed and current.
                if (!failed && !steamGuardRequired && !updateConfirmed)
                {
                    failed = true;
                    steamCmdFailure ??= new SteamCmdFailure(
                        SteamCmdFailureKind.Unknown,
                        "SteamCMD finished without confirming the update. Check the SteamCMD output for the reason.",
                        Retryable: true);
                    var unconfirmed = new SteamCmdOutput(DateTimeOffset.UtcNow, steamCmdFailure.Message, true);
                    steamCmdConsoleBuffer.Append(server.Id, unconfirmed.Line, unconfirmed.IsError);
                    await realtimeNotifier.ConsoleLineAsync(server.Id, unconfirmed, CancellationToken.None);
                    await operationTimeline.AppendOutputAsync(execution.Id, unconfirmed.Line, unconfirmed.IsError, null, CancellationToken.None);
                }

                if (!SteamCmdRetryPolicy.ShouldRetry(failed, steamCmdFailure, attempt, retrySettings))
                {
                    break;
                }

                var retryMessage = SteamCmdRetryPolicy.GetRetryMessage(steamCmdFailure, attempt + 1, retrySettings);
                steamCmdConsoleBuffer.Append(server.Id, retryMessage, isError: false);
                await realtimeNotifier.ConsoleLineAsync(server.Id, new SteamCmdOutput(DateTimeOffset.UtcNow, retryMessage, false), CancellationToken.None);
                await operationTimeline.AppendOutputAsync(execution.Id, retryMessage, false, null, CancellationToken.None);
                await operationTimeline.StartStageAsync(execution.Id, OperationStageKind.ServerFileUpdate, retryMessage, CancellationToken.None);
                await Task.Delay(SteamCmdRetryPolicy.GetRetryDelay(retrySettings), operationToken);
            }

            if (!steamGuardRequired && !string.Equals(steamCredentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase))
            {
                await steamCredentialStore.MarkSessionValidatedAsync(steamCredentials.LoginName, server.SteamCmdDirectory, CancellationToken.None);
            }

            if (failed)
            {
                await operationTimeline.FailStageAsync(
                    execution.Id,
                    OperationStageKind.ServerFileUpdate,
                    steamCmdFailure?.Message ?? "SteamCMD server file update failed.",
                    CancellationToken.None);
            }
            else
            {
                await operationTimeline.CompleteStageAsync(execution.Id, OperationStageKind.ServerFileUpdate, "SteamCMD server file update completed.", CancellationToken.None);
            }

            var executablePath = ResolveExecutable(server, provider);
            server.InstalledBuildId = await steamCmdService.TryReadInstalledBuildIdAsync(server.InstallationDirectory, server.GameDefinition.SteamServerAppId, operationToken);
            if (File.Exists(executablePath))
            {
                server.ExecutablePath = executablePath;
                server.WorkingDirectory = server.InstallationDirectory;
            }

            var installation = await dbContext.ServerInstallations.FirstOrDefaultAsync(x => x.GameServerId == server.Id, CancellationToken.None);
            if (installation is null)
            {
                dbContext.ServerInstallations.Add(new ServerInstallation
                {
                    GameServerId = server.Id,
                    RootPath = server.InstallationDirectory,
                    ExecutablePath = executablePath,
                    SteamLibraryPath = Path.Combine(server.InstallationDirectory, "steamapps"),
                    InstalledBuildId = server.InstalledBuildId,
                    LastValidatedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                installation.RootPath = server.InstallationDirectory;
                installation.ExecutablePath = executablePath;
                installation.SteamLibraryPath = Path.Combine(server.InstallationDirectory, "steamapps");
                installation.InstalledBuildId = server.InstalledBuildId;
                installation.LastValidatedAt = DateTimeOffset.UtcNow;
            }

            server.UpdateStatus = failed ? ServerUpdateStatus.Failed : ServerUpdateStatus.Current;
            server.RuntimeState = ServerRuntimeState.Stopped;
            server.StartedAt = null;
            server.LastKnownProcessId = null;
            var resultMessage = failed ? steamCmdFailure?.Message ?? "SteamCMD update failed." : "SteamCMD update completed.";

            if (!failed)
            {
                await operationTimeline.StartStageAsync(execution.Id, OperationStageKind.ConfigValidation, "Validating updated server files.", CancellationToken.None);
                if (File.Exists(executablePath))
                {
                    await operationTimeline.CompleteStageAsync(execution.Id, OperationStageKind.ConfigValidation, "Updated server executable is present.", CancellationToken.None);
                }
                else
                {
                    failed = true;
                    server.UpdateStatus = ServerUpdateStatus.Failed;
                    resultMessage = $"Updated server executable was not found: {executablePath}";
                    await operationTimeline.FailStageAsync(execution.Id, OperationStageKind.ConfigValidation, resultMessage, CancellationToken.None);
                }
            }

            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = failed ? "UpdateFailed" : "UpdateCompleted",
                Severity = failed ? "Error" : "Information",
                Message = resultMessage
            });
            await auditWriter.WriteAsync(userId, "UpdateServer", server.Name, failed ? "Failed" : "Succeeded", CancellationToken.None);
            await dbContext.SaveChangesAsync(CancellationToken.None);
            if (failed && notificationService is not null)
            {
                await notificationService.NotifyServerEventAsync(
                    server.Name,
                    "UpdateFailed",
                    "Error",
                    resultMessage,
                    CancellationToken.None);
            }

            if (wasRunning && !failed)
            {
                serverLock.Dispose();
                lockReleased = true;
                await operationTimeline.StartStageAsync(execution.Id, OperationStageKind.Restart, "Restarting server after update.", CancellationToken.None);
                await StartAsync(server.Id, userId, CancellationToken.None);
                await operationTimeline.CompleteStageAsync(execution.Id, OperationStageKind.Restart, "Server restarted after update.", CancellationToken.None);
            }
            else
            {
                await operationTimeline.SkipStageAsync(
                    execution.Id,
                    OperationStageKind.Restart,
                    wasRunning ? "Restart skipped because update failed." : "Server was not running before update.",
                    CancellationToken.None);
            }

            await operationTimeline.FinishAsync(
                execution.Id,
                failed ? TaskExecutionState.Failed : TaskExecutionState.Succeeded,
                resultMessage,
                CancellationToken.None);
            await realtimeNotifier.ServerChangedAsync(server.Id, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            server.UpdateStatus = ServerUpdateStatus.Failed;
            server.RuntimeState = ServerRuntimeState.Stopped;
            server.StartedAt = null;
            server.LastKnownProcessId = null;
            if (execution is not null)
            {
                await operationTimeline.FinishAsync(execution.Id, TaskExecutionState.Cancelled, "Update cancelled.", CancellationToken.None);
            }

            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "UpdateCancelled",
                Severity = "Warning",
                Message = "Server update was cancelled."
            });
            await auditWriter.WriteAsync(userId, "UpdateServer", server.Name, "Cancelled", CancellationToken.None);
            await dbContext.SaveChangesAsync(CancellationToken.None);
            await realtimeNotifier.ServerChangedAsync(server.Id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            server.UpdateStatus = ServerUpdateStatus.Failed;
            server.RuntimeState = ServerRuntimeState.Stopped;
            server.StartedAt = null;
            server.LastKnownProcessId = null;
            if (execution is not null)
            {
                await operationTimeline.FailRunningStageAsync(execution.Id, ex.Message, CancellationToken.None);
                await operationTimeline.FinishAsync(execution.Id, TaskExecutionState.Failed, ex.Message, CancellationToken.None);
            }

            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "UpdateFailed",
                Severity = "Error",
                Message = ex.Message
            });
            await auditWriter.WriteAsync(userId, "UpdateServer", server.Name, "Failed", CancellationToken.None);
            await dbContext.SaveChangesAsync(CancellationToken.None);
            if (notificationService is not null)
            {
                await notificationService.NotifyServerEventAsync(
                    server.Name,
                    "UpdateFailed",
                    "Error",
                    ex.Message,
                    CancellationToken.None);
            }

            await realtimeNotifier.ServerChangedAsync(server.Id, CancellationToken.None);
            throw;
        }
        finally
        {
            if (!lockReleased)
            {
                serverLock.Dispose();
            }

            updateCoordinator.Complete(serverId);
        }
    }

    public async Task<bool> CancelUpdateAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var cancelled = updateCoordinator.Cancel(serverId);
        if (!cancelled)
        {
            return false;
        }

        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "UpdateCancelRequested",
            Severity = "Warning",
            Message = "Update cancellation was requested."
        });
        await auditWriter.WriteAsync(userId, "CancelUpdate", server.Name, "Requested", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
        return true;
    }

    public async Task ReconcileStateAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "reconcile-state", cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        if (server.RuntimeState == ServerRuntimeState.Updating)
        {
            throw new InvalidOperationException("State cannot be reconciled while an update is running.");
        }

        var before = server.RuntimeState;
        var snapshot = await processManager.GetSnapshotAsync(server, cancellationToken);
        if (snapshot is { IsRunning: true })
        {
            server.RuntimeState = ServerRuntimeState.Running;
            server.LastKnownProcessId = snapshot.ProcessId;
            server.StartedAt = snapshot.StartedAt ?? server.StartedAt ?? DateTimeOffset.UtcNow;
        }
        else
        {
            if (server.RuntimeState is ServerRuntimeState.Running or ServerRuntimeState.Starting or ServerRuntimeState.Unresponsive)
            {
                server.RuntimeState = ServerRuntimeState.Crashed;
                server.LastCrashAt = DateTimeOffset.UtcNow;
            }
            else
            {
                server.RuntimeState = ServerRuntimeState.Stopped;
            }

            server.StartedAt = null;
            server.LastKnownProcessId = null;
        }

        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "StateReconciled",
            Severity = "Information",
            Message = $"Runtime state reconciled from {before} to {server.RuntimeState}."
        });
        await auditWriter.WriteAsync(userId, "ReconcileServerState", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.ServerChangedAsync(server.Id, cancellationToken);
        await realtimeNotifier.DashboardChangedAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        using var serverLock = await locks.AcquireServerLockAsync(serverId, "delete", cancellationToken);
        var server = await LoadServerAsync(serverId, cancellationToken);
        if (server.RuntimeState is ServerRuntimeState.Running or ServerRuntimeState.Starting or ServerRuntimeState.Updating)
        {
            await processManager.StopAsync(server.Id, TimeSpan.FromSeconds(30), cancellationToken);
        }

        var pathsToDelete = await GetOwnedServerDirectoriesAsync(server, cancellationToken);
        var backupArchivePaths = await dbContext.BackupRecords
            .Where(x => x.BackupDefinition != null && x.BackupDefinition.GameServerId == server.Id)
            .Select(x => x.ArchivePath)
            .ToListAsync(cancellationToken);

        foreach (var path in pathsToDelete)
        {
            ValidateDeletePath(path);
        }

        var backupDefinitionIds = await dbContext.BackupDefinitions
            .Where(x => x.GameServerId == server.Id)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        dbContext.BackupRecords.RemoveRange(dbContext.BackupRecords.Where(x => backupDefinitionIds.Contains(x.BackupDefinitionId)));
        dbContext.BackupDefinitions.RemoveRange(dbContext.BackupDefinitions.Where(x => x.GameServerId == server.Id));
        dbContext.ServerInstallations.RemoveRange(dbContext.ServerInstallations.Where(x => x.GameServerId == server.Id));
        dbContext.LaunchParameters.RemoveRange(dbContext.LaunchParameters.Where(x => x.GameServerId == server.Id));
        dbContext.ServerModAssignments.RemoveRange(dbContext.ServerModAssignments.Where(x => x.GameServerId == server.Id));
        dbContext.ServerMetrics.RemoveRange(dbContext.ServerMetrics.Where(x => x.GameServerId == server.Id));
        dbContext.ServerProcessRecords.RemoveRange(dbContext.ServerProcessRecords.Where(x => x.GameServerId == server.Id));
        dbContext.ScheduledTasks.RemoveRange(dbContext.ScheduledTasks.Where(x => x.GameServerId == server.Id));
        dbContext.TaskExecutions.RemoveRange(dbContext.TaskExecutions.Where(x => x.GameServerId == server.Id));
        dbContext.ServerEvents.RemoveRange(dbContext.ServerEvents.Where(x => x.GameServerId == server.Id));
        var profileName = $"configuration:{server.Id:N}";
        var profile = await dbContext.ServerProfiles.FirstOrDefaultAsync(x => x.Name == profileName, cancellationToken);
        if (profile is not null)
        {
            dbContext.ServerProfileRevisions.RemoveRange(dbContext.ServerProfileRevisions.Where(x => x.ServerProfileId == profile.Id));
            dbContext.ServerProfiles.Remove(profile);
        }

        foreach (var assignment in server.ModAssignments.Where(x => x.ModPreset is not null))
        {
            var isShared = await dbContext.ServerModAssignments.AnyAsync(
                x => x.ModPresetId == assignment.ModPresetId && x.GameServerId != server.Id,
                cancellationToken);
            if (!isShared)
            {
                dbContext.ModPresetEntries.RemoveRange(dbContext.ModPresetEntries.Where(x => x.ModPresetId == assignment.ModPresetId));
                dbContext.ModPresets.Remove(assignment.ModPreset!);
            }
        }

        dbContext.GameServers.Remove(server);

        await auditWriter.WriteAsync(userId, "DeleteServer", server.Name, "Succeeded", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        foreach (var path in backupArchivePaths.Where(x => !string.IsNullOrWhiteSpace(x)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            DeleteFileIfSafe(path);
        }

        foreach (var path in pathsToDelete)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }

        await realtimeNotifier.DashboardChangedAsync(cancellationToken);
    }

    private async Task<string[]> GetOwnedServerDirectoriesAsync(GameServer server, CancellationToken cancellationToken)
    {
        var candidatePaths = new[]
        {
            server.ConfigurationDirectory,
            server.ProfileDirectory,
            server.InstallationDirectory,
            server.SteamCmdDirectory
        };

        var otherServers = await dbContext.GameServers
            .Where(x => x.Id != server.Id)
            .Select(x => new { x.ConfigurationDirectory, x.ProfileDirectory, x.InstallationDirectory, x.SteamCmdDirectory })
            .ToListAsync(cancellationToken);

        var sharedPaths = otherServers
            .SelectMany(x => new[] { x.ConfigurationDirectory, x.ProfileDirectory, x.InstallationDirectory, x.SteamCmdDirectory })
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return candidatePaths
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(Path.GetFullPath)
            .Where(x => !sharedPaths.Contains(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => x.Length)
            .ToArray();
    }


    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers
            .Include(x => x.GameDefinition)
            .Include(x => x.LaunchParameters)
            .Include(x => x.ModAssignments)
                .ThenInclude(x => x.ModPreset)
                    .ThenInclude(x => x!.Entries)
                        .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");


    private void RestoreDayZBattleEyeConfig(GameServer server)
    {
        try
        {
            var repaired = DayZBattleEyeConfigFiles.RestoreBeforeStart(server.ProfileDirectory);
            if (repaired is not null)
            {
                dbContext.ServerEvents.Add(new ServerEvent
                {
                    GameServerId = server.Id,
                    EventType = "BattlEyeConfigRestored",
                    Severity = "Information",
                    Message = repaired
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not fatal: the server can still start, only RCon may be unavailable.
            dbContext.ServerEvents.Add(new ServerEvent
            {
                GameServerId = server.Id,
                EventType = "BattlEyeConfigRestoreFailed",
                Severity = "Warning",
                Message = $"Could not restore the BattlEye config, RCon may not work: {ex.Message}"
            });
        }
    }

    private static IReadOnlyList<string> GetLogDirectories(GameServer server, string workingDirectory) =>
        new[] { server.ProfileDirectory, workingDirectory }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToArray();

    // "Success! App '233780' fully installed." or "Success! App '233780' already up to date."
    private static bool IsAppUpdateConfirmed(string line, int appId) =>
        line.Contains("Success!", StringComparison.OrdinalIgnoreCase)
        && line.Contains($"'{appId}'", StringComparison.Ordinal);
}
