# Bohemia Server Manager

Bohemia Server Manager is a self-hosted ASP.NET Core and Blazor web application
for operating dedicated Arma 3, Arma Reforger, DayZ, and DayZ Experimental
servers from a browser.

The project focuses on local, single-host server management today: provisioning,
SteamCMD updates, Workshop/mod preset management, configuration editing,
operation timelines, live console output, monitoring, audit logs, and basic
notification delivery.

## Disclaimer

This project is independent community software. It is not affiliated with,
endorsed by, sponsored by, or officially supported by Bohemia Interactive a.s.,
Valve Corporation, Steam, or the developers/publishers of Arma 3, Arma Reforger,
DayZ, or DayZ Experimental.

All game names, logos, trademarks, service names, and related assets belong to
their respective owners. This manager only automates local dedicated-server
administration workflows and does not include or redistribute game server files,
SteamCMD, Workshop content, or proprietary Bohemia Interactive assets.

## Supported Games

- Arma 3
- Arma Reforger
- DayZ
- DayZ Experimental

## Features

### Server operations

- Guided dedicated-server creation with automatic port conflict avoidance.
- Start, stop, restart, update, cancel update, and delete workflows.
- Safe process execution using structured `ProcessStartInfo.ArgumentList`.
- Runtime state tracking, crash detection, process metadata, CPU affinity, and
  process priority support.
- Startup recovery for interrupted operations and stale transient server states.

### SteamCMD and Workshop

- Global SteamCMD folder and credential settings.
- Anonymous or authenticated SteamCMD login.
- Steam Guard code handling, session cache validation, and retry workflows.
- Configurable SteamCMD retry attempts and retry delay.
- Live SteamCMD output buffering with persisted bounded operation output.
- SteamCMD failure classification with user-facing summaries.
- Arma 3 / DayZ Steam Workshop preset management.
- Batched Workshop downloads through a single SteamCMD session.
- Per-mod update status, retry failed mods, key synchronization, and
  update-available checks.
- Arma 3 Launcher HTML preset import/export.
- Reforger add-on preset support using official Reforger Workshop metadata,
  dependency expansion, scenario preset discovery, and server.json integration.

### Configuration management

- Game-aware form editors for Arma 3, Arma Reforger, DayZ, and DayZ Experimental.
- Raw configuration editor with line numbers, editable styling, and find support.
- Configuration revisions before overwrite.
- Default configuration generation and reset.
- Arma 3 mission management, mission parameters, headless-client arguments, and
  custom difficulty profile generation.
- DayZ BattlEye/RCON configuration management.
- Reforger scenario selector and add-on output preservation.

### Monitoring and history

- Live dashboard and server-detail refresh through SignalR.
- Server query/RCON health probes and status chips.
- Historical charts for CPU, memory, players, query state, and RCON state.
- Query/RCON health transition events.
- Throttled disk space warning events.
- Recent events, operation history, operation stages, and persisted output logs.

### Administration

- ASP.NET Core Identity authentication with roles, lockout, secure cookies,
  CSRF protection, and authorization policies.
- SQLite by default with optional PostgreSQL provider support.
- Scheduler foundation with create/list/enable/disable/delete actions and
  time-zone-aware cron execution.
- Profiles page with create/edit/duplicate/delete/search and revision counts.
- Backup policy and backup record review foundation.
- Logs page for recent server events and operation output.
- Audit log page with filters and before/after JSON details.
- Discord notification provider for important server/update/scheduler events.
- Windows service and systemd helper guidance.

## Current Scope

The manager is currently built for local host management. Remote host agents,
multi-host dashboards, centralized remote command execution, remote log
streaming, and remote SteamCMD operations are planned follow-up work.

Some lower-priority areas are intentionally tracked as future work, including
backup execution/retention, restore workflows, scheduler edit/delete polish,
configuration import/export/compare polish, generic webhooks, SMTP email, and a
restricted file manager.

See [`docs/remaining-work-and-next-steps.md`](docs/remaining-work-and-next-steps.md)
for the detailed development roadmap.

## Requirements

- .NET SDK 10.0 or newer for development.
- Windows 10+, Windows Server 2019+, or a modern Linux distribution.
- SteamCMD network access from the account running the manager.
- Write access to the configured SteamCMD, server installation, profile,
  configuration, data, and log directories.
- HTTPS reverse proxy for production browser access.

## Quick Start

Run locally:

```powershell
dotnet restore
dotnet run --project src/BohemiaServerManager.Web
```

Open the displayed local URL and log in with the default first-run administrator:

- Username: `admin`
- Password: `admin1234`

Change this account immediately after first login.

On Windows, default storage paths are:

- Server root: `C:\servers`
- SteamCMD: `C:\steamcmd`
- App data, SQLite database, and Data Protection keys: `Data` under the app
  content root
- App logs: `logs` under the app content root

## Production Deployment

Use the deployment guides in `docs`:

- [`docs/windows.md`](docs/windows.md) for Windows service and IIS/ARR reverse
  proxy deployments.
- [`docs/linux.md`](docs/linux.md) for systemd and nginx deployments.
- [`docs/docker.md`](docs/docker.md) for containerized web manager deployments.
- [`docs/operations.md`](docs/operations.md) for backup, SteamCMD, and
  troubleshooting notes.

For IIS/ARR deployments, WebSocket support is required for Blazor Server and
SignalR. The Windows guide includes the required ARR timeout, disk cache, worker
process, and forwarded-header notes.

## Database

SQLite is used by default:

```json
{
  "Database": { "Provider": "Sqlite" },
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=Data/app.db;Cache=Shared"
  }
}
```

PostgreSQL can be enabled through configuration:

```json
{
  "Database": { "Provider": "PostgreSQL" },
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Database=bsm;Username=bsm;Password=change-me"
  }
}
```

Use EF Core migrations before production schema changes:

```powershell
dotnet ef migrations add MigrationName --project src/BohemiaServerManager.Infrastructure --startup-project src/BohemiaServerManager.Web
dotnet ef database update --project src/BohemiaServerManager.Infrastructure --startup-project src/BohemiaServerManager.Web
```

## Development

Build:

```powershell
dotnet build BohemiaGamesServerManager.sln
```

Run tests:

```powershell
dotnet test
```

Project layout:

- `src/BohemiaServerManager.Web` - Blazor web application and UI.
- `src/BohemiaServerManager.Core` - entities, models, enums, and abstractions.
- `src/BohemiaServerManager.Infrastructure` - EF Core, SteamCMD, process,
  configuration, Workshop, scheduler, notification, and monitoring services.
- `tests/BohemiaServerManager.Tests` - regression and verification tests.
- `docs` - deployment, operations, and project planning documentation.

## Security Notes

- Run the manager under a dedicated operating-system account.
- Restrict approved server directories to the minimum required paths.
- Preserve `Data/DataProtection-Keys` between deployments. Deleting it invalidates
  authentication cookies, antiforgery tokens, protected Steam credentials, and
  cached Steam sessions.
- Put the app behind HTTPS in production.
- Rotate the default administrator password immediately.
- Store Steam, admin, and RCON secrets only through the manager settings/forms.
- Keep SteamCMD, server, profile, configuration, data, and log directory
  permissions limited to the service account and administrators.
- Use firewall rules to expose only the web port and required game/query/RCON
  ports.
- Review write paths before exposing the manager outside a trusted admin network.

## Documentation

Additional documentation is available in the [`docs`](docs) directory.
