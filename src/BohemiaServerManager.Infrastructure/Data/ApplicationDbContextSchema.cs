using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BohemiaServerManager.Infrastructure.Data;

public static class ApplicationDbContextSchema
{
    public static async Task InitializeSchemaAsync(this ApplicationDbContext dbContext, CancellationToken cancellationToken = default)
    {
        var provider = dbContext.Database.ProviderName ?? "";
        if (await ShouldUseMigrationsAsync(dbContext, provider, cancellationToken))
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
            await dbContext.EnsureCompatibilitySchemaAsync(cancellationToken);
            return;
        }

        await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        await dbContext.EnsureOperationalSchemaAsync(cancellationToken);
        await dbContext.EnsureCompatibilitySchemaAsync(cancellationToken);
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

    public static async Task EnsureCompatibilitySchemaAsync(this ApplicationDbContext dbContext, CancellationToken cancellationToken = default)
    {
        var provider = dbContext.Database.ProviderName ?? "";
        if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            if (await SqliteTableExistsAsync(dbContext, "WorkshopMods", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "WorkshopMods", "RemoteUpdatedAt", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "WorkshopMods" ADD COLUMN "RemoteUpdatedAt" TEXT NULL;""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "WorkshopMods", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "WorkshopMods", "RemoteVersion", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "WorkshopMods" ADD COLUMN "RemoteVersion" TEXT NULL;""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "GameServers", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "GameServers", "ModKeySyncMode", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "GameServers" ADD COLUMN "ModKeySyncMode" INTEGER NOT NULL DEFAULT 1;""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "GameServers", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "GameServers", "CustomKeysDirectory", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "GameServers" ADD COLUMN "CustomKeysDirectory" TEXT NULL;""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "ScheduledTasks", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "ScheduledTasks", "NextRunAt", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "ScheduledTasks" ADD COLUMN "NextRunAt" TEXT NULL;""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "ScheduledTasks", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "ScheduledTasks", "LastRunAt", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "ScheduledTasks" ADD COLUMN "LastRunAt" TEXT NULL;""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "ScheduledTasks", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "ScheduledTasks", "LastResult", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "ScheduledTasks" ADD COLUMN "LastResult" TEXT NOT NULL DEFAULT '';""",
                    cancellationToken);
            }

            if (await SqliteTableExistsAsync(dbContext, "ModPresetEntries", cancellationToken)
                && !await SqliteColumnExistsAsync(dbContext, "ModPresetEntries", "IsHeadlessClientSide", cancellationToken))
            {
                await dbContext.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "ModPresetEntries" ADD COLUMN "IsHeadlessClientSide" INTEGER NOT NULL DEFAULT 0;""",
                    cancellationToken);
            }

            return;
        }

        if (provider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            await dbContext.Database.ExecuteSqlRawAsync(
                """
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = current_schema()
                            AND table_name = 'WorkshopMods'
                    ) THEN
                        ALTER TABLE "WorkshopMods"
                            ADD COLUMN IF NOT EXISTS "RemoteUpdatedAt" timestamp with time zone NULL;

                        ALTER TABLE "WorkshopMods"
                            ADD COLUMN IF NOT EXISTS "RemoteVersion" text NULL;
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = current_schema()
                            AND table_name = 'GameServers'
                    ) THEN
                        ALTER TABLE "GameServers"
                            ADD COLUMN IF NOT EXISTS "ModKeySyncMode" integer NOT NULL DEFAULT 1;

                        ALTER TABLE "GameServers"
                            ADD COLUMN IF NOT EXISTS "CustomKeysDirectory" text NULL;
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = current_schema()
                            AND table_name = 'ScheduledTasks'
                    ) THEN
                        ALTER TABLE "ScheduledTasks"
                            ADD COLUMN IF NOT EXISTS "NextRunAt" timestamp with time zone NULL;

                        ALTER TABLE "ScheduledTasks"
                            ADD COLUMN IF NOT EXISTS "LastRunAt" timestamp with time zone NULL;

                        ALTER TABLE "ScheduledTasks"
                            ADD COLUMN IF NOT EXISTS "LastResult" text NOT NULL DEFAULT '';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = current_schema()
                            AND table_name = 'ModPresetEntries'
                    ) THEN
                        ALTER TABLE "ModPresetEntries"
                            ADD COLUMN IF NOT EXISTS "IsHeadlessClientSide" boolean NOT NULL DEFAULT false;
                    END IF;
                END $$;
                """,
                cancellationToken);
        }
    }

    private static async Task<bool> ShouldUseMigrationsAsync(ApplicationDbContext dbContext, string provider, CancellationToken cancellationToken)
    {
        if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            var tableCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'")
                .SingleAsync(cancellationToken);
            if (tableCount == 0)
            {
                return false;
            }

            var migrationHistoryCount = await dbContext.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'")
                .SingleAsync(cancellationToken);
            return migrationHistoryCount > 0;
        }

        if (provider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return false;
    }

    private static async Task<bool> SqliteTableExistsAsync(
        ApplicationDbContext dbContext,
        string tableName,
        CancellationToken cancellationToken)
    {
        var count = await ExecuteSqliteScalarAsync(
            dbContext,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name",
            ("$name", tableName),
            cancellationToken);

        return Convert.ToInt32(count) > 0;
    }

    private static async Task<bool> SqliteColumnExistsAsync(
        ApplicationDbContext dbContext,
        string tableName,
        string columnName,
        CancellationToken cancellationToken)
    {
        var count = await ExecuteSqliteScalarAsync(
            dbContext,
            $"SELECT COUNT(*) FROM pragma_table_info('{tableName}') WHERE name = $name",
            ("$name", columnName),
            cancellationToken);

        return Convert.ToInt32(count) > 0;
    }

    private static async Task<object?> ExecuteSqliteScalarAsync(
        ApplicationDbContext dbContext,
        string commandText,
        (string Name, object Value) parameter,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State == ConnectionState.Closed;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = commandText;
            var dbParameter = command.CreateParameter();
            dbParameter.ParameterName = parameter.Name;
            dbParameter.Value = parameter.Value;
            command.Parameters.Add(dbParameter);
            return await command.ExecuteScalarAsync(cancellationToken);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
