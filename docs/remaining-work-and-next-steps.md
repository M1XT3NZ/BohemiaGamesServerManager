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
- Full dark-only "server panel" UI redesign (Pterodactyl/AMP-inspired, violet accent) across shell, navigation, and all pages; light mode removed.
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
- Legacy SQLite schema compatibility checks for existing local databases without EF migration history.
- Operations page retry count chips, bulk clear actions, and output download.
- Server detail attention state for Steam Guard and interrupted operations.
- Query/RCON health probes and status chips.
- Global log retention settings and manual per-server cleanup.
- Scheduler foundation with create, list, enable, disable, and delete actions.
- Scheduler creation UX with daily, weekday, weekly, and every-few-hours schedule builders.
- Scheduler execution worker with time-zone-aware cron evaluation, persisted execution records, missed-run handling through persisted next run times, and collision checks for already-running schedule executions.
- Scheduler list now shows next run, last run, and last result.
- PostgreSQL startup path adjusted away from the SQLite migration.
- PostgreSQL model-script verification test and migration verification guide.
- Live console SignalR subscription, pause/resume, line limits, and slice-based virtualization.
- Steam query protocol parsing for player count, max players, and mission/map monitoring.
- Event-driven dashboard and server detail monitoring updates from backend monitoring events.
- Historical metric charts for CPU, memory, players, query state, and RCON state.
- Platform process validation, priority parsing, CPU affinity parsing, and clearer process start diagnostics.
- Windows service and systemd helper commands in Settings.
- Workshop metadata resolution for friendly mod names when adding IDs or collections.
- Global Workshop preset management page.
- Mod preset creation, rename, duplicate, delete, ordered entries, enable toggles, and remove actions.
- Assignment of one mod preset to multiple compatible servers.
- Workshop collection import into global mod presets.
- Mod preset JSON export and import.
- Official Arma 3 Launcher HTML preset import.
- Profiles page with create, edit, duplicate, delete, search, and revision counts.
- Backups page foundation for backup policy management and backup record review.
- Logs page for recent server events and persisted operation output.
- Audit log page for recorded user actions.
- Workshop mod status summaries on server and preset pages.
- Metadata-only Workshop update checks.
- Remote Workshop update timestamp storage.
- Update-available mod state without starting SteamCMD downloads.
- Detailed game-specific configuration form editors for Arma 3, DayZ, DayZ Experimental, and Arma Reforger.
- Game-aware configuration save/load path that preserves raw unknown settings where possible.
- Expanded Arma 3 server.cfg form editor with grouped security, network, voting, voice, mission, headless client, and file access settings.
- Arma 3 configuration form support for multiple managed missions with add, remove, reorder, difficulty selection, and structured mission parameters.
- Arma 3 mission form saves preserve custom/unmanaged child classes inside `class Missions` when they do not contain a mission template.
- Create-server port allocation now skips ports already assigned to managed servers and ports currently bound by local TCP/UDP listeners.
- Mod key synchronization modes for copy, symbolic links, Windows directory junctions, and direct/custom keys folder references.
- Arma 3 headless client mod preset entries with `-clientMod` launch argument generation and JSON import/export preservation.
- Official Arma 3 Launcher-compatible HTML preset export from Arma 3 mod presets.
- DayZ Stable and DayZ Experimental Workshop preset handling clarified as separate game-branch targets, including branch/app labels, assignment messaging, and regression coverage.
- Reforger add-on IDs accepted in server/global mod presets, written to `server.json` `game.mods` before server start, with existing version pins preserved and unsupported Steam collection/update paths guarded.
- Reforger Workshop metadata resolver using the official Reforger Workshop page payload for add-on names, versions, file sizes, dependency expansion, and scenario presets.
- Reforger add-on dependency expansion for server and global presets with dependency-first `server.json` output and stored remote version pins.
- Reforger scenario preset selector in the configuration form based on enabled Reforger add-ons.
- Reforger Workshop browser on server and global preset pages with browse-all, search, pagination, add actions, and dependency-aware preset insertion.
- Workshop page UX split into focused Add/Browse, Mods, and Servers tabs with compact preset selection.
- Arma 3 custom difficulty profile form support for writing `class DifficultyPresets` to the configured `.Arma3Profile`, including AI preset, AI skill/precision, and gameplay assist toggles.
- Arma 3 launch arguments now use the configured profile name via `-name`.
- DayZ configuration form now surfaces managed profile/economy paths, writes the `BattlEye` server flag, and manages BattlEye RCON settings through `BEServer_x64.cfg`.
- Raw configuration editor upgraded from a plain text area to a local line-numbered editor with clearer editable styling and find support.
- Notification settings foundation with Discord webhook configuration and a Settings-page save-and-test action.
- Discord notification delivery wired for crash detection, Steam Guard required, server update failures, Workshop mod update failures, and scheduled task failures.
- Audit log page now has structured action/result/user filters and a selected-entry detail panel with before/after JSON display.
- Monitoring now records Query/RCON health transition events and throttled disk space warning events.
- Server History now surfaces health/disk event counts, latest health event context, and event severity chips.
- Arma 3 mission editor now includes an Antistasi preset that writes structured `class Params` values for automatic save loading, setup log level, and debug console logging.

## Phase 1 Remaining

- No remaining Phase 1 items currently tracked.

## Phase 2 Remaining

- No remaining Phase 2 items currently tracked.

## Phase 3 Remaining

- No remaining Phase 3 items currently tracked.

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

## Phase 5 Remaining

These items are intentionally tracked as lower-priority follow-up work, not current priorities.

- Scheduled update pipeline.
- Backup execution worker.
- Backup retention execution/enforcement.
- Restore preview.
- Selective restore.
- Backup verification.
- Restart warning sequences.
- RCON or game-message warning delivery.
- Scheduler edit action.
- Scheduler delete confirmation.
- Configuration download action.
- Configuration upload/import action.
- Configuration compare UI.
- Configuration revision preview, restore confirmation, and revision download polish.
- Import existing installations.
- Import preview grid.
- Existing startup script parsing.
- Existing service definition detection.
- Generic webhook notifications.
- SMTP email notifications.
- Notification test dialogs for generic webhook and SMTP email.
- Restricted file manager.
- ZIP extract and create actions.
- Arma 3 Overthrow mission-specific configuration preset.
- ACE/CBA server settings editor.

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

Work should continue phase by phase. Phase 1 is complete enough to start Phase 2.

### Phase 2 Work

Phase 2 is complete enough to start Phase 3.

Recommended order:

1. Move to Phase 3 configuration editor and import workflow polish.

### Phase 3 Work

Start after Phase 2 is stable.

Recommended order:

1. Phase 3 is complete enough to start Phase 4 or continue cross-cutting hardening.

### Phase 4 Work

Start after the local manager is solid.

Recommended order:

1. Remote host agent.
2. Secure registration.
3. Multi-host dashboard.
4. Remote commands, logs, files, SteamCMD operations, and metrics.

### Phase 5 Work

Track as non-priority follow-up work until explicitly promoted:

1. Scheduled update pipeline.
2. Backup execution, retention, restore, and verification.
3. Restart warning flow and RCON/game-message delivery.
4. Scheduler edit/delete polish.
5. Configuration download/upload, compare UI, and revision preview/restore/download polish.
6. Import existing installations, import preview, startup script parsing, and service definition detection.
7. Generic webhook and SMTP email notifications with provider-specific test dialogs.
8. Restricted file manager and ZIP extract/create actions.
9. Additional Arma 3 mission presets such as Overthrow, plus an ACE/CBA settings editor.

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

Continue BohemiaServerManager. Phase 1, Phase 2, and Phase 3 are complete enough to start Phase 4 or continue cross-cutting hardening. Treat scheduled updates, backup execution, restart warning delivery, scheduler edit/delete polish, configuration download/upload/compare/revision polish, import existing installations, generic webhook notifications, SMTP email notifications, restricted file manager, ZIP extract/create actions, additional Arma 3 mission presets such as Overthrow, and ACE/CBA settings as Phase 5 low-priority follow-up work unless explicitly promoted. Do not stop any running app process unless you started it in the current session. First inspect the repo and current implementation, then update docs/remaining-work-and-next-steps.md after the change.
