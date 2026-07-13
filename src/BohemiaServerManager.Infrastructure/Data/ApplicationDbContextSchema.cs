using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Data;

public static class ApplicationDbContextSchema
{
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
        }
    }
}
