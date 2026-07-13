# PostgreSQL Migration Verification

Use this checklist before switching a host from SQLite to PostgreSQL.

## Temporary Database Check

1. Start PostgreSQL locally or in Docker.
2. Create an empty database.
3. Set configuration:

```json
{
  "Database": {
    "Provider": "PostgreSQL"
  },
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=bohemia_manager_test;Username=postgres;Password=postgres"
  }
}
```

4. Run migrations:

```powershell
dotnet ef database update --project src\BohemiaServerManager.Infrastructure\BohemiaServerManager.Infrastructure.csproj --startup-project src\BohemiaServerManager.Web\BohemiaServerManager.Web.csproj --context ApplicationDbContext
```

5. Start the web application and confirm:

- Login works.
- Game definitions exist.
- Scheduler page loads.
- Operations page loads.
- Settings page can save SteamCMD retry and log retention settings.

## Existing SQLite Hosts

Before changing providers:

1. Stop the manager.
2. Back up `Data\app.db`.
3. Export server profiles and configuration files.
4. Create and verify the PostgreSQL database.
5. Migrate data using a controlled export/import process.

Do not point an existing SQLite database connection string at PostgreSQL. The provider and database format are different.

## Startup Behavior

Fresh databases use EF Core migrations.

Older local SQLite databases created before migrations still use the compatibility schema repair path for operational tables.
