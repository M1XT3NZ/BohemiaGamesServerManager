using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Providers;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Core.Validation;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Platform;
using BohemiaServerManager.Infrastructure.Services;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BohemiaServerManager.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBohemiaServerManagerInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var provider = configuration.GetValue("Database:Provider", "Sqlite");
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Data Source=Data/app.db;Cache=Shared";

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
        services.AddSingleton<IOperationLockManager, OperationLockManager>();
        services.AddSingleton<IPathSecurityService, PathSecurityService>();
        services.AddSingleton<UpdateOperationCoordinator>();
        services.AddSingleton<IProcessManager, LocalProcessManager>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<ISteamCredentialStore, SteamCredentialStore>();
        services.AddScoped<IServerCommandService, ServerCommandService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddSingleton<IServerQueryService, SteamServerQueryService>();
        services.AddScoped<ServerProvisioningService>();
        services.AddScoped<ServerConfigurationService>();
        services.AddScoped<ServerReadinessService>();
        services.AddScoped<ServerSettingsService>();
        services.AddScoped<ServerLogService>();
        services.AddScoped<ServerMetricHistoryService>();
        services.AddScoped<ServerModService>();
        services.AddScoped<ModPresetService>();
        services.AddScoped<SchedulerService>();
        services.AddScoped<OperationTimelineService>();
        services.AddScoped<ApplicationSettingsService>();
        services.AddSingleton<ISteamCmdService, SteamCmdService>();
        services.AddHttpClient<IWorkshopCollectionResolver, WorkshopCollectionResolver>();
        services.AddHttpClient<IWorkshopFileMetadataResolver, SteamWorkshopFileMetadataResolver>();
        services.AddHostedService<OperationRecoveryHostedService>();
        services.AddHostedService<ServerMonitoringService>();
        return services;
    }
}
