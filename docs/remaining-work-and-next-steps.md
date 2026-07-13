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

## Phase 1 Remaining

- More detailed final retry summaries in Operations.
- Server Update tab attention state for Steam Guard and interrupted operations.
- Stronger live console virtualization for large output.
- Log rotation settings.
- Query/RCON/player count/current mission monitoring.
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
- Scheduler.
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

- PostgreSQL migration verification.
- PostgreSQL verification.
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

### 1. Operations Polish

Improve operation review and recovery ergonomics.

Recommended scope:

- Add final retry summaries to operation headers.
- Add clear all completed and clear all succeeded actions.
- Add operation output download.
- Add server detail Update tab attention state for Steam Guard and interrupted operations.
- Add pagination once operation history grows.

This is the best next step because update operations now persist enough data to make the review UI more useful.

### 2. Log Rotation Settings

Add retention controls for console and file logs.

Recommended scope:

- Add per-server log retention settings.
- Add maximum retained log size.
- Add retained days setting.
- Add manual cleanup action.
- Show cleanup results in operation/history events.

This builds on the restricted log browser and persisted operation output.

### 3. Query/RCON Monitoring

Start filling the monitoring gaps that make the dashboard more useful.

Recommended scope:

- Add query health state separate from process state.
- Add RCON health state where supported.
- Add player count/current mission fields when query data is available.
- Record query timeout events without crashing monitoring.

This should be kept small and provider-aware.

### 4. PostgreSQL Migration Verification

Verify the new migration flow against PostgreSQL.

Recommended scope:

- Run migrations against a temporary PostgreSQL database.
- Confirm old SQLite databases still use schema repair.
- Document migration commands and backup guidance.

This should happen before adding scheduler, backup, and file-manager metadata tables.

## Suggested Next Session Prompt

Continue BohemiaServerManager. Current priority: operations polish, including final retry summaries, operation output download, bulk clear actions, and server detail attention states. Do not stop any running app process unless you started it in the current session. First inspect the repo and current implementation, then update docs/remaining-work-and-next-steps.md after the change.
