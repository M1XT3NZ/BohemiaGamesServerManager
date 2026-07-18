using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<ManagedHost> ManagedHosts => Set<ManagedHost>();
    public DbSet<GameDefinition> GameDefinitions => Set<GameDefinition>();
    public DbSet<GameServer> GameServers => Set<GameServer>();
    public DbSet<ServerInstallation> ServerInstallations => Set<ServerInstallation>();
    public DbSet<ServerProfile> ServerProfiles => Set<ServerProfile>();
    public DbSet<ServerProfileRevision> ServerProfileRevisions => Set<ServerProfileRevision>();
    public DbSet<LaunchParameter> LaunchParameters => Set<LaunchParameter>();
    public DbSet<WorkshopMod> WorkshopMods => Set<WorkshopMod>();
    public DbSet<ModPreset> ModPresets => Set<ModPreset>();
    public DbSet<ModPresetEntry> ModPresetEntries => Set<ModPresetEntry>();
    public DbSet<ServerModAssignment> ServerModAssignments => Set<ServerModAssignment>();
    public DbSet<ScheduledTask> ScheduledTasks => Set<ScheduledTask>();
    public DbSet<TaskExecution> TaskExecutions => Set<TaskExecution>();
    public DbSet<TaskExecutionStage> TaskExecutionStages => Set<TaskExecutionStage>();
    public DbSet<TaskExecutionLogEntry> TaskExecutionLogEntries => Set<TaskExecutionLogEntry>();
    public DbSet<BackupDefinition> BackupDefinitions => Set<BackupDefinition>();
    public DbSet<BackupRecord> BackupRecords => Set<BackupRecord>();
    public DbSet<ServerProcessRecord> ServerProcessRecords => Set<ServerProcessRecord>();
    public DbSet<ServerMetric> ServerMetrics => Set<ServerMetric>();
    public DbSet<ServerEvent> ServerEvents => Set<ServerEvent>();
    public DbSet<NotificationProvider> NotificationProviders => Set<NotificationProvider>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<ApplicationSetting> ApplicationSettings => Set<ApplicationSetting>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<GameDefinition>().HasIndex(x => new { x.Kind, x.Branch }).IsUnique();
        builder.Entity<GameServer>().Property(x => x.ModKeySyncMode).HasDefaultValue(ModKeySyncMode.Copy);
        builder.Entity<GameServer>().HasIndex(x => new { x.ManagedHostId, x.Port });
        builder.Entity<GameServer>().HasIndex(x => new { x.ManagedHostId, x.QueryPort });
        builder.Entity<GameServer>().HasIndex(x => new { x.ManagedHostId, x.RconPort });
        builder.Entity<ApplicationSetting>().HasIndex(x => x.Key).IsUnique();
        builder.Entity<WorkshopMod>().HasIndex(x => new { x.GameDefinitionId, x.WorkshopId }).IsUnique();
        builder.Entity<TaskExecutionStage>().HasIndex(x => new { x.TaskExecutionId, x.StageKind }).IsUnique();
        builder.Entity<TaskExecutionLogEntry>().HasIndex(x => new { x.TaskExecutionId, x.Sequence }).IsUnique();
        builder.Entity<TaskExecutionStage>()
            .HasOne(x => x.TaskExecution)
            .WithMany(x => x.Stages)
            .HasForeignKey(x => x.TaskExecutionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<TaskExecutionLogEntry>()
            .HasOne(x => x.TaskExecution)
            .WithMany(x => x.Logs)
            .HasForeignKey(x => x.TaskExecutionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<GameDefinition>().HasData(CoreDataSeeder.GetGameDefinitions());
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
            }

            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}

public static class KnownIds
{
    public static readonly Guid LocalHost = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly Guid Arma3Definition = Guid.Parse("20000000-0000-0000-0000-000000000001");
    public static readonly Guid ArmaReforgerDefinition = Guid.Parse("20000000-0000-0000-0000-000000000002");
    public static readonly Guid DayZDefinition = Guid.Parse("20000000-0000-0000-0000-000000000003");
    public static readonly Guid DayZExperimentalDefinition = Guid.Parse("20000000-0000-0000-0000-000000000004");
}
