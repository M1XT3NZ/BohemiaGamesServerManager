# Remaining Work and Next Steps

This document captures the remaining implementation phases for Bohemia Server Manager and the recommended order for continuing development.

## Current State

Recently completed work includes:

- Global SteamCMD credentials.
- Steam Guard/session cache workflow.
- Global SteamCMD folder setting.
- New server default paths under the configured server root.
- Per-server and bulk actions to move managed servers to the global SteamCMD folder.
- Batched Workshop downloads through one SteamCMD session.
- Per-mod update status in the Mods tab.
- Retry failed Workshop mod updates.
- Destructive server deletion for owned server files.
- Editable server settings.
- Default configuration generation.
- Dark theme and main UX pass.
- Persistent operation timelines for server and Workshop updates.
- Durable Workshop update start actions that continue after navigation.
- Operations page with stage status, duration, cancellation, and retry actions.
- SteamCMD failure classification with safer user-facing summaries.
- Restricted per-server log file browser in the Console tab.
- Steam Guard email-code detection for Settings login tests.
- Settings login retry flow that reruns SteamCMD with the entered Steam Guard code.
- Live Steam Guard code submission during a running Settings login test.
- Concurrent chunk-based SteamCMD output capture for partial interactive prompts.
- EF Core split-query configuration for multi-collection loads.
- SQLite-safe Operations ordering that avoids server-side `DateTimeOffset` sorting.
- Startup recovery for operations interrupted by a manager restart.
- Recovery of servers left in stale transient states after manager restart.
- Operations page Steam Guard code entry with save-and-retry.
- Operations page clear action for completed operation records.
- Workshop collection preview with duplicate detection before import.
- Workshop collection import-and-update action.
- SteamCMD retry policy for retryable server update and Workshop update failures.
- Retry attempt messages shown in operation output.
- Configurable SteamCMD retry attempts and retry delay in Settings.
- Structured SteamCMD progress parsing without invented percentages.
- Persisted bounded operation output for update operations.
- Operations page filtering by server, action, state, and attention state.
- Initial EF Core migration and migration-aware startup initialization.
- Operations page retry count chips, bulk clear actions, and output download.
- Server detail attention state for Steam Guard and interrupted operations.
- Query/RCON health probes and status chips.
- Global log retention settings and manual per-server cleanup.
- Scheduler foundation with create, list, enable, disable, and delete actions.
- PostgreSQL startup path adjusted away from the SQLite migration.
- PostgreSQL model-script verification test and migration verification guide.

## Phase 1 Remaining

- Stronger live console virtualization for large output.
- Player count/current mission monitoring through game query protocols.
- Historical metric charts.
- More complete platform-specific process handling.
- Windows service and systemd helper commands.

## Phase 2 Remaining

- Full mod preset management page.
- Assign one mod preset to multiple servers.
- Duplicate mod presets.
- Import and export mod presets.
- Drag-and-drop mod ordering with existing up/down fallback.
- Compare installed mods against required mods.
- Detect outdated Workshop mods.
- Update availability checks for mods.
- More complete key synchronization options:
  - copy
  - symbolic link
  - Windows directory junction
  - direct folder reference
- Arma 3 headless client mod presets.
- Arma 3 preset import and export.
- DayZ stable/experimental-specific mod handling polish.
- Reforger addon dependency handling.
- Reforger scenario/addon preset support.
- Scheduler execution worker.
- Restart warning sequences.
- RCON or game-message warning delivery.
- Scheduled update pipeline.
- Backups.
- Backup retention.
- Restore preview.
- Selective restore.
- Backup verification.

## Phase 3 Remaining

- Detailed game-specific configuration editors.
- Strongly typed forms for:
  - Arma 3 server configuration
  - Arma 3 basic configuration
  - Arma 3 difficulty settings
  - Arma 3 mission rotation
  - DayZ server configuration
  - DayZ profile and economy paths
  - Reforger JSON configuration
  - BattlEye and RCON settings
- Raw editor integration with Monaco or CodeMirror.
- Search and replace in raw editor.
- Line numbers.
- Syntax highlighting.
- Configuration compare UI.
- Configuration download and upload.
- Import existing installations.
- Import preview grid.
- Existing startup script parsing.
- Existing service definition detection.
- Notifications:
  - Discord webhook
  - generic webhook
  - SMTP email
- Notification test dialogs.
- Audit log page.
- Restricted file manager.
- ZIP extract and create actions.
- Advanced metrics.
- Query/RCON health timeline.
- Disk space warning events.

## Phase 4 Remaining

- Remote host agent.
- Multi-host dashboard.
- Agent registration.
- Secure token or certificate communication.
- Agent command execution.
- Remote log streaming.
- Remote file operations.
- Remote SteamCMD operations.
- Remote metrics reporting.
- Centralized multi-host operations.

## Cross-Cutting Remaining

- Live PostgreSQL database verification in an environment with PostgreSQL or Docker.
- Docker deployment hardening.
- Production install documentation updates.
- More granular authorization policy coverage per action.
- User and role management polish.
- Security review of write paths.
- Upload restrictions for the future file manager.
- Full documentation pass.
- Packaging and publish scripts for Windows and Linux.
- More tests for UI validation.
- More tests for SignalR state updates.

## Recommended Next Logical Steps

### 1. Scheduler Execution Worker

Turn the scheduler foundation into real automation.

Recommended scope:

- Add a hosted scheduler worker.
- Calculate due schedules with time-zone-aware cron evaluation.
- Persist `TaskExecution` records for each scheduled run.
- Execute start, stop, restart, server update, mod update, validation, backup, and cleanup actions through existing services.
- Apply operation locks so schedules cannot collide with manual operations.
- Add missed-run handling after manager restart.

This is the next highest value step because the scheduler UI and data service now exist but do not execute actions yet.

### 2. Backup Foundation

Implement the backup pipeline before scheduled backup actions are wired deeply.

Recommended scope:

- Add backup definitions and service methods for manual backups.
- Include configuration, profiles, missions, save data, logs, mod presets, and manager database.
- Exclude large Workshop folders by default.
- Add compression, verification, retention, and restore preview.
- Add MudBlazor backup page actions and confirmation dialogs.

This pairs directly with scheduler execution and update safety.

### 3. Query Protocol Depth

Extend the current health probes into useful game status.

Recommended scope:

- Parse player counts and mission/map where each game exposes it.
- Add provider-specific query behavior.
- Record query timeout events without crashing monitoring.
- Feed dashboard and monitoring charts from persisted metrics.

### 4. Operation Retention And Pagination

Keep operation history usable as records grow.

Recommended scope:

- Add server-side pagination to Operations.
- Add operation retention settings.
- Add cleanup of old persisted operation output.
- Add export for selected operation records.

### 5. Live PostgreSQL Verification

Run the documented PostgreSQL verification when PostgreSQL or Docker is available.

Recommended scope:

- Run against a temporary PostgreSQL database.
- Confirm `EnsureCreated` startup succeeds.
- Confirm generated PostgreSQL schema contains expected tables and seed data.
- Confirm SQLite startup still uses the migration path for new SQLite databases.

## Suggested Next Session Prompt

Continue BohemiaServerManager. Current priority: implement the scheduler execution worker, then the backup foundation. Do not stop any running app process unless you started it in the current session. First inspect the repo and current implementation, then update docs/remaining-work-and-next-steps.md after the change.
