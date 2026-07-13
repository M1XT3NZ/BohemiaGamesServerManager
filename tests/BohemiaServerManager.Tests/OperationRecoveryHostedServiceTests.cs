using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BohemiaServerManager.Tests;

public sealed class OperationRecoveryHostedServiceTests
{
    [Fact]
    public async Task StartAsync_marks_interrupted_operations_failed_and_recovers_transient_server_state()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();

        Guid serverId;
        Guid operationId;
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();

            db.ManagedHosts.Add(new ManagedHost
            {
                Id = KnownIds.LocalHost,
                Name = "Local",
                MachineName = "test-host",
                OperatingSystem = "test",
                Architecture = "x64",
                IsLocal = true,
                IsOnline = true
            });

            var server = new GameServer
            {
                ManagedHostId = KnownIds.LocalHost,
                GameDefinitionId = KnownIds.Arma3Definition,
                Name = "Interrupted Server",
                RuntimeState = ServerRuntimeState.Updating,
                UpdateStatus = ServerUpdateStatus.Updating,
                LastKnownProcessId = 1234,
                StartedAt = DateTimeOffset.UtcNow
            };
            db.GameServers.Add(server);

            var operation = new TaskExecution
            {
                GameServer = server,
                ActionKind = ScheduledActionKind.UpdateServer,
                State = TaskExecutionState.Running,
                ResultMessage = "Updating."
            };
            operation.Stages.Add(new TaskExecutionStage
            {
                StageKind = OperationStageKind.ServerFileUpdate,
                State = TaskExecutionState.Running,
                SortOrder = 10,
                Message = "Updating server files."
            });
            operation.Stages.Add(new TaskExecutionStage
            {
                StageKind = OperationStageKind.Restart,
                State = TaskExecutionState.Queued,
                SortOrder = 20,
                Message = "Waiting."
            });
            db.TaskExecutions.Add(operation);
            await db.SaveChangesAsync();

            serverId = server.Id;
            operationId = operation.Id;
        }

        var service = new OperationRecoveryHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<OperationRecoveryHostedService>.Instance);

        await service.StartAsync(CancellationToken.None);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var operation = await db.TaskExecutions
                .Include(x => x.Stages)
                .SingleAsync(x => x.Id == operationId);
            var server = await db.GameServers.SingleAsync(x => x.Id == serverId);

            operation.State.Should().Be(TaskExecutionState.Failed);
            operation.FinishedAt.Should().NotBeNull();
            operation.ResultMessage.Should().Contain("interrupted");
            operation.Stages.Single(x => x.StageKind == OperationStageKind.ServerFileUpdate).State.Should().Be(TaskExecutionState.Failed);
            operation.Stages.Single(x => x.StageKind == OperationStageKind.Restart).State.Should().Be(TaskExecutionState.Skipped);

            server.RuntimeState.Should().Be(ServerRuntimeState.Stopped);
            server.UpdateStatus.Should().Be(ServerUpdateStatus.Failed);
            server.LastKnownProcessId.Should().BeNull();
            server.StartedAt.Should().BeNull();

            (await db.ServerEvents.CountAsync(x => x.GameServerId == serverId && x.EventType == "OperationInterrupted")).Should().Be(1);
            (await db.ServerEvents.CountAsync(x => x.GameServerId == serverId && x.EventType == "ServerStateRecovered")).Should().Be(1);
        }
    }
}
