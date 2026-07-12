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

Anonymous login is used where supported. Authenticated Steam login and Steam Guard handling are represented in the SteamCMD service model, and secrets must be supplied through protected configuration or future encrypted secret storage.

Steam passwords and tokens are never written to normal logs by the SteamCMD runner.

## Troubleshooting

- If a server will not start, verify executable path, working directory, and generated launch preview.
- If SteamCMD fails, check the live operation output and ensure the service account can write to SteamCMD and installation directories.
- If ports conflict, edit the server ports before starting.
- If the dashboard stops updating, verify SignalR websocket proxy settings.
- If SQLite cannot open the database, check directory permissions.

## Theme Customization

The central MudBlazor theme is defined in `src/BohemiaServerManager.Web/Services/AppTheme.cs`. Change palette, typography, and layout values there instead of hard-coding visual settings in Razor components.
