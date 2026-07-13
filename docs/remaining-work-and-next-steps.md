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
- Scheduler creation UX with daily, weekday, weekly, and every-few-hours schedule builders.
- PostgreSQL startup path adjusted away from the SQLite migration.
- PostgreSQL model-script verification test and migration verification guide.
- Live console SignalR subscription, pause/resume, line limits, and slice-based virtualization.

## Phase 1 Remaining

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

Work should continue phase by phase. Do not start Phase 2 feature work until the remaining Phase 1 items are complete or intentionally deferred.

### Phase 1 Completion

Finish the first usable server-management baseline.

Recommended order:

1. Query protocol depth:
   - player count
   - current mission or map
   - provider-aware query behavior
   - timeout events that do not crash monitoring
2. Historical metric charts for CPU, memory, disk, player count, query state, and RCON state.
3. Platform process handling polish:
   - Windows background/service-friendly behavior
   - Linux dedicated-user/systemd-friendly behavior
   - child process handling
   - priority and affinity hardening
4. Windows service and systemd helper commands.

Phase 1 is complete when a local server can be created, configured, started, stopped, updated, monitored, logged, and administered without requiring raw technical knowledge for ordinary workflows.

### Phase 2 Work

Start only after Phase 1 completion.

Recommended order:

1. Full mod preset management.
2. Mod comparison, missing/outdated detection, and update availability checks.
3. Complete key synchronization options.
4. Game-specific mod polish:
   - Arma 3 headless client presets
   - Arma 3 preset import/export
   - DayZ stable/experimental handling
   - Reforger addon/scenario/dependency handling
5. Scheduler execution worker:
   - hosted worker
   - time-zone-aware schedule evaluation
   - persisted execution records
   - missed-run handling after manager restart
   - operation locks to prevent collisions
6. Restart warning flow:
   - 30, 15, 10, 5, and 1 minute warning presets
   - per-schedule warning settings
   - RCON or game-message delivery where available
7. Scheduled update pipeline.
8. Backup foundation:
   - manual backup
   - scheduled backup
   - backup before update/config changes
   - compression
   - retention
   - verification
   - restore preview
   - selective restore
9. Better schedule list:
   - next run time
   - last run result
   - edit action
   - delete confirmation

### Phase 3 Work

Start after Phase 2 is stable.

Recommended order:

1. Detailed game-specific configuration editors.
2. Raw editor integration with Monaco or CodeMirror.
3. Configuration compare, upload, download, and revision workflow.
4. Import existing installations.
5. Notifications.
6. Audit log page.
7. Restricted file manager.
8. Advanced metrics, including Query/RCON health timeline and disk warning events.

### Phase 4 Work

Start after the local manager is solid.

Recommended order:

1. Remote host agent.
2. Secure registration.
3. Multi-host dashboard.
4. Remote commands, logs, files, SteamCMD operations, and metrics.

### Cross-Cutting Work

Do alongside the active phase when it supports the current work.

Recommended items:

- Live PostgreSQL verification when PostgreSQL or Docker is available.
- Docker deployment hardening.
- Documentation updates for completed phase features.
- Authorization and security review of touched action paths.
- Packaging and publish scripts once Phase 1 is complete.
- Additional UI validation and SignalR tests as pages mature.

## Suggested Next Session Prompt

Continue BohemiaServerManager. Current priority: finish Phase 1 before starting Phase 2. Start with query/player/mission monitoring, then historical metric charts, then platform process handling polish. Do not stop any running app process unless you started it in the current session. First inspect the repo and current implementation, then update docs/remaining-work-and-next-steps.md after the change.
