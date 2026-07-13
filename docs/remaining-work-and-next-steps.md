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

## Phase 1 Remaining

- Persistent operation view for server updates and mod updates.
- Move Workshop mod updates fully off page lifetime.
- Store update stages durably so navigation and browser refreshes do not hide progress.
- Better SteamCMD failure classification:
  - Steam Guard required
  - invalid credentials
  - missing license or access
  - private or removed Workshop item
  - network failure
  - disk or permission failure
- Improved SteamCMD progress parsing without fake percentages.
- Retry policy for SteamCMD operations with configurable retry delay.
- Live Steam Guard waiting state in the UI.
- Process re-detection after manager restart using executable path, working directory, and command-line signature.
- Stronger live console virtualization for large output.
- Log file browser.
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

- Database migrations instead of `EnsureCreated`.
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

### 1. Persistent Operation View

Build a durable operation model and UI before adding more update features.

Recommended scope:

- Add operation stage records or structured task detail records.
- Track stages for:
  - Steam login/session
  - server file update
  - Workshop batch update
  - key synchronization
  - configuration validation
  - optional restart
- Show current stage, status, duration, and failure message.
- Show the latest operation on the server detail page.
- Add an operations/history detail view.

This is the best next step because server and mod updates already work better, but the user still needs a clear, persistent view of what happened.

### 2. Background Workshop Update Execution

Move mod updates out of direct page actions.

Recommended scope:

- Add a hosted background queue for Workshop update jobs.
- Start mod updates from the UI and immediately return.
- Keep running after navigation.
- Persist task execution records.
- Stream output through the existing console buffer and SignalR.
- Support cancellation through a stored operation token.

This should reuse the current batched SteamCMD and per-mod status implementation.

### 3. SteamCMD Failure Classification

Convert raw SteamCMD output into clearer failure categories.

Recommended scope:

- Add a parser/classifier service.
- Map known output lines to stable failure codes.
- Store a short failure summary on the operation.
- Keep raw output available separately.
- Show actionable messages in the UI.

This will make failed Workshop downloads and login problems easier to understand.

### 4. Workshop Collection Import Preview

Improve collection import before expanding mod preset features.

Recommended scope:

- Resolve collection IDs into preview rows.
- Show new, duplicate, and invalid entries.
- Add `Import` and `Import and Update`.
- Preserve ordering from the collection where possible.

This reduces accidental bad imports and pairs well with the new batch update pipeline.

### 5. Database Migrations

Move from `EnsureCreated` to migrations before adding more persistent tables.

Recommended scope:

- Add initial EF Core migration.
- Add startup migration flow.
- Add migration documentation.
- Verify SQLite.
- Verify PostgreSQL separately.

This should happen before adding operation-stage tables, scheduler tables, backup details, or file-manager metadata.

## Suggested Next Session Prompt

Continue BohemiaServerManager. Current priority: implement a persistent operation view and move Workshop mod updates off page lifetime so updates keep running after navigation. Do not start or leave any app instances running. First inspect the repo and current implementation, then implement the smallest durable operation model needed for server updates and Workshop updates.
