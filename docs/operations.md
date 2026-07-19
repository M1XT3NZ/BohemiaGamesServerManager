# Operations

## Backup and Restore

Back up these directories regularly:

- Manager database directory
- Manager logs
- Server configuration directories
- Profile directories
- Mission and save directories

Workshop directories can be large and are not recommended for default backups.

Before restoring, stop affected game servers and keep a copy of the current database and configuration files.

## SteamCMD Authentication

Anonymous login is used by default. Configure authenticated Steam login in the Settings page when a dedicated server app requires a Steam account. If Steam requires Steam Guard, enter the current Steam Guard code in Settings before running the next update. The code is cleared after one SteamCMD operation consumes it.

Steam passwords, Steam Guard codes, and tokens are never written to normal logs by the SteamCMD runner.

## Troubleshooting

- If a server will not start, verify executable path, working directory, and generated launch preview.
- If SteamCMD fails, check the live operation output and ensure the service account can write to SteamCMD and installation directories.
- If SteamCMD exits with code `7` immediately after downloading/updating SteamCMD itself, retry the operation. This is usually a transient bootstrap relaunch from a fresh or deleted SteamCMD folder, not a server-file permission failure.
- If ports conflict, edit the server ports before starting. During server creation, the manager automatically advances to the next free managed/local TCP/UDP port block when the selected ports are already assigned or bound locally.
- If the dashboard stops updating, verify SignalR websocket proxy settings.
- If SQLite cannot open the database, check directory permissions.

## Theme Customization

The central MudBlazor theme is defined in `src/BohemiaServerManager.Web/Services/AppTheme.cs`. Change palette, typography, and layout values there instead of hard-coding visual settings in Razor components.
