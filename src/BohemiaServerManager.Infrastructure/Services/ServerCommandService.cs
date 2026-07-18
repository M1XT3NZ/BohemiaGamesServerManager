using System.Text.Json;
using System.Text.Json.Nodes;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerCommandService(
    ApplicationDbContext dbContext,
    IProcessManager processManager,
    ISteamCmdService steamCmdService,
    ISteamCredentialStore steamCredentialStore,
    IGameServerProviderRegistry providerRegistry,
    IOperationLockManager locks,
    IAuditWriter auditWriter,
    IServerConsoleBuffer consoleBuffer,
    IRealtimeNotifier realtimeNotifier,
    UpdateOperationCoordinator updateCoordinator,
    OperationTimelineService operationTimeline,
    ApplicationSettingsService applicationSettings) : IServerCommandService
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
                server.ProcessPriority), cancellationToken);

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
                await operationTimeline.StartStageAsync(
                    execution.Id,
                    OperationStageKind.ServerFileUpdate,
                    SteamCmdRetryPolicy.GetAttemptMessage("Updating server files with SteamCMD.", attempt, retrySettings),
                    CancellationToken.None);

                await foreach (var output in steamCmdService.InstallOrUpdateAsync(request, operationToken))
                {
                    consoleBuffer.Append(server.Id, output.Line, output.IsError);
                    await realtimeNotifier.ConsoleLineAsync(server.Id, output, CancellationToken.None);
                    await operationTimeline.AppendOutputAsync(execution.Id, output.Line, output.IsError, SteamCmdProgressParser.Parse(output.Line), CancellationToken.None);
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
                        await operationTimeline.CompleteStageAsync(execution.Id, OperationStageKind.SteamLogin, execution.ResultMessage, CancellationToken.None);
                        await realtimeNotifier.ServerChangedAsync(server.Id, CancellationToken.None);
                    }

                    failed |= output.IsError
                        && (failure?.Kind is not SteamCmdFailureKind.SteamGuardRequired)
                        && (failure is not null
                            || output.Line.Contains("failed", StringComparison.OrdinalIgnoreCase)
                            || output.Line.Contains("exited with code", StringComparison.OrdinalIgnoreCase));
                }

                if (!SteamCmdRetryPolicy.ShouldRetry(failed, steamCmdFailure, attempt, retrySettings))
                {
                    break;
                }

                var retryMessage = SteamCmdRetryPolicy.GetRetryMessage(steamCmdFailure, attempt + 1, retrySettings);
                consoleBuffer.Append(server.Id, retryMessage, isError: false);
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

    private static void DeleteFileIfSafe(string path)
    {
        ValidateDeletePath(Path.GetDirectoryName(path) ?? path);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void ValidateDeletePath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrWhiteSpace(path)
            || string.Equals(path, root, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to delete unsafe path: {path}");
        }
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

    private static string ResolveExecutable(GameServer server, IGameServerProvider provider)
    {
        if (!string.IsNullOrWhiteSpace(server.ExecutablePath))
        {
            return server.ExecutablePath;
        }

        var executable = provider.GetExecutableName(server.GameDefinition!, OperatingSystem.IsWindows());
        return Path.Combine(server.InstallationDirectory, executable);
    }

    private static string? ValidateStartInputs(string executablePath, string workingDirectory, string configurationPath)
    {
        if (!Directory.Exists(workingDirectory))
        {
            return $"Working directory does not exist: {workingDirectory}";
        }

        if (!File.Exists(configurationPath))
        {
            return $"Configuration file does not exist: {configurationPath}";
        }

        if (!File.Exists(executablePath))
        {
            return $"Server executable was not found. Run Update first or correct the installation path. Expected: {executablePath}";
        }

        return null;
    }

    private static async Task SyncReforgerAddonPresetAsync(
        GameServer server,
        string configurationPath,
        CancellationToken cancellationToken)
    {
        var assignedEntries = server.ModAssignments
            .Where(x => x.ModPreset is not null)
            .SelectMany(x => x.ModPreset!.Entries)
            .ToArray();
        if (server.ModAssignments.All(x => x.ModPreset is null))
        {
            return;
        }

        var addonMods = assignedEntries
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .Select(x => x.WorkshopMod)
            .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.WorkshopId))
            .Cast<WorkshopMod>()
            .DistinctBy(x => x.WorkshopId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var content = await File.ReadAllTextAsync(configurationPath, cancellationToken);
        var root = JsonNode.Parse(content)?.AsObject() ?? new JsonObject();
        var game = root["game"] as JsonObject ?? new JsonObject();
        if (game.Parent is null)
        {
            root["game"] = game;
        }

        var existingVersions = (game["mods"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(x => new
            {
                ModId = x["modId"]?.GetValue<string>(),
                Version = x["version"]?.GetValue<string>()
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.ModId) && !string.IsNullOrWhiteSpace(x.Version))
            .GroupBy(x => x.ModId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Version!, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        game["mods"] = new JsonArray(addonMods
            .Select(mod =>
            {
                var item = new JsonObject
                {
                    ["modId"] = mod.WorkshopId,
                    ["name"] = string.IsNullOrWhiteSpace(mod.Title) ? mod.WorkshopId : mod.Title
                };
                if (!string.IsNullOrWhiteSpace(mod.RemoteVersion))
                {
                    item["version"] = mod.RemoteVersion;
                }
                else if (existingVersions.TryGetValue(mod.WorkshopId, out var version))
                {
                    item["version"] = version;
                }

                return item;
            })
            .ToArray<JsonNode?>());

        await File.WriteAllTextAsync(
            configurationPath,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            cancellationToken);
    }

    private static bool IsSteamGuardRequired(string line) =>
        line.Contains("steam guard code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("two-factor code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("2fa code required", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldUseCachedSteamLogin(
        SteamCredentials credentials,
        string? steamGuardCode,
        SteamSessionStatus session,
        string steamCmdDirectory) =>
        string.IsNullOrWhiteSpace(steamGuardCode)
        && !string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase)
        && session.ValidatedAt is not null
        && string.Equals(session.LoginName, credentials.LoginName, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(session.SteamCmdDirectory)
        && string.Equals(Path.GetFullPath(session.SteamCmdDirectory), Path.GetFullPath(steamCmdDirectory), StringComparison.OrdinalIgnoreCase);
}
