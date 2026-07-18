using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Infrastructure.Services;

public interface IScheduledActionRunner
{
    Task<string> RunAsync(ScheduledTask task, CancellationToken cancellationToken);
}

public sealed class ScheduledActionRunner(
    IServerCommandService commands,
    ServerModService modService) : IScheduledActionRunner
{
    public async Task<string> RunAsync(ScheduledTask task, CancellationToken cancellationToken)
    {
        var serverId = task.GameServerId
            ?? throw new InvalidOperationException("Scheduled action requires a server.");

        switch (task.ActionKind)
        {
            case ScheduledActionKind.Start:
                await commands.StartAsync(serverId, userId: null, cancellationToken);
                return "Server start completed.";

            case ScheduledActionKind.Stop:
                await commands.StopAsync(serverId, userId: null, cancellationToken);
                return "Server stop completed.";

            case ScheduledActionKind.Restart:
                await commands.RestartAsync(serverId, userId: null, cancellationToken);
                return "Server restart completed.";

            case ScheduledActionKind.UpdateServer:
                await commands.UpdateAsync(serverId, userId: null, cancellationToken);
                return "Server update completed.";

            case ScheduledActionKind.UpdateMods:
                await modService.UpdateEnabledModsAsync(serverId, cancellationToken);
                return "Workshop mod update completed.";

            case ScheduledActionKind.ValidateFiles:
                throw new InvalidOperationException("Scheduled validate-files actions are not implemented yet.");

            case ScheduledActionKind.CreateBackup:
            case ScheduledActionKind.DeleteOldBackups:
                throw new InvalidOperationException("Scheduled backup actions are not implemented yet.");

            case ScheduledActionKind.SendRestartWarning:
                throw new InvalidOperationException("Scheduled restart warnings are not implemented yet.");

            case ScheduledActionKind.ExecuteCustomScript:
                throw new InvalidOperationException("Scheduled custom scripts are not implemented yet.");

            default:
                throw new InvalidOperationException($"Scheduled action {task.ActionKind} is not supported.");
        }
    }
}
