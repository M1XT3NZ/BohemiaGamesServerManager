using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Data;

public static class ApplicationDbContextSchema
{
    public static async Task InitializeSchemaAsync(this ApplicationDbContext dbContext, CancellationToken cancellationToken = default)
    {
        var provider = dbContext.Database.ProviderName ?? "";
        if (await ShouldUseMigrationsAsync(dbContext, provider, cancellationToken))
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
            return;
        }

        await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        await dbContext.EnsureOperationalSchemaAsync(cancellationToken);
    }

    public static async Task EnsureOperationalSchemaAsync(this ApplicationDbContext dbContext, CancellationToken cancellationToken = default)
    {
        var provider = dbContext.Database.ProviderName ?? "";
        if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "TaskExecutionStages" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_TaskExecutionStages" PRIMARY KEY,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    "TaskExecutionId" TEXT NOT NULL,
                    "StageKind" INTEGER NOT NULL,
                    "State" INTEGER NOT NULL,
                    "SortOrder" INTEGER NOT NULL,
                    "StartedAt" TEXT NULL,
                    "FinishedAt" TEXT NULL,
                    "Message" TEXT NOT NULL,
                    "FailureMessage" TEXT NOT NULL,
                    "RetryAction" TEXT NOT NULL,
                    CONSTRAINT "FK_TaskExecutionStages_TaskExecutions_TaskExecutionId"
                        FOREIGN KEY ("TaskExecutionId") REFERENCES "TaskExecutions" ("Id") ON DELETE CASCADE
                );
                """, cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_TaskExecutionStages_TaskExecutionId_StageKind"
                    ON "TaskExecutionStages" ("TaskExecutionId", "StageKind");
                """, cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "TaskExecutionLogEntries" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_TaskExecutionLogEntries" PRIMARY KEY,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    "TaskExecutionId" TEXT NOT NULL,
                    "Timestamp" TEXT NOT NULL,
                    "Sequence" INTEGER NOT NULL,
                    "IsError" INTEGER NOT NULL,
                    "Line" TEXT NOT NULL,
                    "ProgressState" TEXT NOT NULL,
                    "ProgressPercent" INTEGER NULL,
                    CONSTRAINT "FK_TaskExecutionLogEntries_TaskExecutions_TaskExecutionId"
                        FOREIGN KEY ("TaskExecutionId") REFERENCES "TaskExecutions" ("Id") ON DELETE CASCADE
                );
                """, cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_TaskExecutionLogEntries_TaskExecutionId_Sequence"
                    ON "TaskExecutionLogEntries" ("TaskExecutionId", "Sequence");
                """, cancellationToken);
            return;
        }

        if (provider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "TaskExecutionStages" (
                    "Id" uuid NOT NULL CONSTRAINT "PK_TaskExecutionStages" PRIMARY KEY,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    "TaskExecutionId" uuid NOT NULL,
                    "StageKind" integer NOT NULL,
                    "State" integer NOT NULL,
                    "SortOrder" integer NOT NULL,
                    "StartedAt" timestamp with time zone NULL,
                    "FinishedAt" timestamp with time zone NULL,
                    "Message" text NOT NULL,
                    "FailureMessage" text NOT NULL,
                    "RetryAction" text NOT NULL,
                    CONSTRAINT "FK_TaskExecutionStages_TaskExecutions_TaskExecutionId"
                        FOREIGN KEY ("TaskExecutionId") REFERENCES "TaskExecutions" ("Id") ON DELETE CASCADE
                );
                """, cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_TaskExecutionStages_TaskExecutionId_StageKind"
                    ON "TaskExecutionStages" ("TaskExecutionId", "StageKind");
                """, cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "TaskExecutionLogEntries" (
                    "Id" uuid NOT NULL CONSTRAINT "PK_TaskExecutionLogEntries" PRIMARY KEY,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    "TaskExecutionId" uuid NOT NULL,
                    "Timestamp" timestamp with time zone NOT NULL,
                    "Sequence" integer NOT NULL,
                    "IsError" boolean NOT NULL,
                    "Line" text NOT NULL,
                    "ProgressState" text NOT NULL,
                    "ProgressPercent" integer NULL,
                    CONSTRAINT "FK_TaskExecutionLogEntries_TaskExecutions_TaskExecutionId"
                        FOREIGN KEY ("TaskExecutionId") REFERENCES "TaskExecutions" ("Id") ON DELETE CASCADE
                );
                """, cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_TaskExecutionLogEntries_TaskExecutionId_Sequence"
                    ON "TaskExecutionLogEntries" ("TaskExecutionId", "Sequence");
                """, cancellationToken);
        }
    }

    private static async Task<bool> ShouldUseMigrationsAsync(ApplicationDbContext dbContext, string provider, CancellationToken cancellationToken)
    {
        if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            var tableCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';")
                .SingleAsync(cancellationToken);
            if (tableCount == 0)
            {
                return true;
            }

            var migrationHistoryCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory';")
                .SingleAsync(cancellationToken);
            return migrationHistoryCount > 0;
        }

        if (provider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            var tableCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public';")
                .SingleAsync(cancellationToken);
            if (tableCount == 0)
            {
                return true;
            }

            var migrationHistoryCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' AND table_name = '__EFMigrationsHistory';")
                .SingleAsync(cancellationToken);
            return migrationHistoryCount > 0;
        }

        return false;
    }
}
