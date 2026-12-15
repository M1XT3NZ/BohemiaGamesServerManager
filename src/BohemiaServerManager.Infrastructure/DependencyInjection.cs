using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Providers;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Core.Validation;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Platform;
using BohemiaServerManager.Infrastructure.Services;
using FluentValidation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BohemiaServerManager.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBohemiaServerManagerInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        var provider = configuration.GetValue("Database:Provider", "Sqlite");
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Data Source=Data/app.db;Cache=Shared";

        if (!string.Equals(provider, "PostgreSQL", StringComparison.OrdinalIgnoreCase))
        {
            connectionString = PrepareSqliteConnection(connectionString, contentRootPath);
        }

        services.AddDbContext<ApplicationDbContext>(options =>
        {
            if (string.Equals(provider, "PostgreSQL", StringComparison.OrdinalIgnoreCase))
            {
                options.UseNpgsql(
                    connectionString,
                    databaseOptions => databaseOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
            }
            else
            {
                options.UseSqlite(
                    connectionString,
                    databaseOptions => databaseOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
            }
        });

        services.AddScoped<IValidator<ServerCreateRequest>, ServerCreateRequestValidator>();
        services.AddScoped<IValidator<ServerSettingsUpdateRequest>, ServerSettingsUpdateRequestValidator>();
        services.AddSingleton<ILaunchParameterBuilder, LaunchParameterBuilder>();
        services.AddSingleton<IGameServerProvider, Arma3ServerProvider>();
        services.AddSingleton<IGameServerProvider, ArmaReforgerServerProvider>();
        services.AddSingleton<IGameServerProvider, DayZServerProvider>();
        services.AddSingleton<IGameServerProvider, DayZExperimentalServerProvider>();
        services.AddSingleton<IGameServerProviderRegistry, GameServerProviderRegistry>();
        services.AddSingleton<IServerConsoleBuffer, ServerConsoleBuffer>();
        services.AddSingleton<ISteamCmdConsoleBuffer, ServerConsoleBuffer>();
        services.AddSingleton<IOperationLockManager, OperationLockManager>();
        services.AddSingleton<IPathSecurityService, PathSecurityService>();
        services.AddSingleton<UpdateOperationCoordinator>();
        services.AddSingleton<IProcessManager, LocalProcessManager>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<ISteamCredentialStore, SteamCredentialStore>();
        services.AddScoped<IServerCommandService, ServerCommandService>();
        services.AddSingleton<HostMetricsSampler>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddSingleton<IServerQueryService, SteamServerQueryService>();
        services.AddScoped(sp => new AppUpdateService(configuration, contentRootPath, sp.GetRequiredService<IAuditWriter>()));
        services.AddScoped<ServerProvisioningService>();
        services.AddScoped<ServerConfigurationService>();
        services.AddScoped<ServerReadinessService>();
        services.AddScoped<ServerSettingsService>();
        services.AddScoped<ServerLogService>();
        services.AddScoped<ServerMetricHistoryService>();
        services.AddScoped<ServerModService>();
        services.AddScoped<ModPresetService>();
        services.AddScoped<SchedulerService>();
        services.AddScoped<SchedulerExecutionService>();
        services.AddScoped<IScheduledActionRunner, ScheduledActionRunner>();
        services.AddScoped<OperationTimelineService>();
        services.AddScoped<ApplicationSettingsService>();
        services.AddSingleton<ISteamCmdService, SteamCmdService>();
        services.AddHttpClient<NotificationService>();
        services.AddHttpClient<IWorkshopCollectionResolver, WorkshopCollectionResolver>();
        services.AddHttpClient<IWorkshopFileMetadataResolver, SteamWorkshopFileMetadataResolver>();
        services.AddHttpClient<IReforgerWorkshopResolver, ReforgerWorkshopResolver>();
        // The Web API key travels in the query string; keep request URLs out of the logs.
        services.AddHttpClient<ISteamWorkshopBrowser, SteamWorkshopBrowser>().RemoveAllLoggers();
        services.AddHostedService<OperationRecoveryHostedService>();
        services.AddHostedService<SchedulerHostedService>();
        services.AddHostedService<ServerMonitoringService>();
        return services;
    }

    private static string PrepareSqliteConnection(string connectionString, string contentRootPath)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        var dataSource = builder.DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) ||
            string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase) ||
            dataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return connectionString;
        }

        var databasePath = Path.IsPathRooted(dataSource)
            ? Path.GetFullPath(dataSource)
            : Path.GetFullPath(dataSource, contentRootPath);
        var databaseDirectory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(databaseDirectory))
        {
            Directory.CreateDirectory(databaseDirectory);
        }

        builder.DataSource = databasePath;
        return builder.ConnectionString;
    }
}
