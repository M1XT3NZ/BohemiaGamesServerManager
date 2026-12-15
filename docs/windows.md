# Windows Installation

Publish:

```powershell
dotnet publish src/BohemiaServerManager.Web -c Release -o C:\bsm\app
```

Create data directories:

```powershell
New-Item -ItemType Directory -Force C:\bsm\app\Data, C:\bsm\app\logs, C:\servers, C:\steamcmd
```

When no paths have been saved in Settings, server storage defaults to `C:\servers` and
SteamCMD defaults to `C:\steamcmd`. Neither path depends on the Windows service account's
system profile.

The `C:\bsm\app\Data\DataProtection-Keys` directory contains the persistent encryption
key ring for authentication cookies and stored Steam credentials. Preserve this directory
between deployments and restrict write access to the service account and administrators.

Run as a Windows service:

```powershell
sc.exe create BohemiaServerManager `
  binPath= '"C:\bsm\app\BohemiaServerManager.Web.exe" --contentRoot "C:\bsm\app"' `
  start= auto `
  DisplayName= "Bohemia Server Manager"
sc.exe start BohemiaServerManager
```

Recommended service account permissions:

- Read and execute on the published app directory
- Modify on manager data and log directories
- Modify on approved server, profile, configuration, and SteamCMD directories

Service logs are written to `C:\bsm\app\logs\manager-YYYYMMDD.log` when the service is
installed with `--contentRoot "C:\bsm\app"`. If the file is missing, verify that the
service account has Modify permission on `C:\bsm\app\logs`.

## Updating

Bohemia Server Manager can update itself from the **Updates** page (Administration menu). The web app
runs as a low-privilege service account and cannot replace its own files, so updates are carried out by
`deploy\windows\Update-BSM.ps1`, run by a scheduled task as SYSTEM. Install it once from an elevated
PowerShell in a checkout of the repository:

```powershell
powershell -ExecutionPolicy Bypass -File deploy\windows\Update-BSM.ps1 -Install
```

This copies the script to `C:\bsm\updater`, locks `C:\bsm\updater`, `C:\bsm\updates`, `C:\bsm\backups`
and `C:\bsm\tools` down to SYSTEM and Administrators (the service account may only write
`C:\bsm\updates\requests`), and registers the task "Bohemia Server Manager Updater", which checks for a
request every minute.

**Update now** on the Updates page queues a request. The task then builds the latest `master` (or
downloads the latest GitHub release), stops the service, backs up `C:\bsm\app` including `Data\` to
`C:\bsm\backups`, deploys while keeping `Data\`, `logs\` and `appsettings.Production.json`, starts the
service and checks that it answers. If it does not, the backup is restored automatically. Game servers
keep running. Status and logs appear on the Updates page and in `C:\bsm\updates`.

The same script works by hand (elevated):

```powershell
C:\bsm\updater\Update-BSM.ps1                               # latest master
C:\bsm\updater\Update-BSM.ps1 -Source Release -Tag v0.1.0   # a GitHub release (omit -Tag for the latest)
C:\bsm\updater\Update-BSM.ps1 -Rollback                     # restore the newest backup
C:\bsm\updater\Update-BSM.ps1 -Uninstall                    # remove the scheduled task
```

Building from source needs the .NET 10 SDK; when it is missing the script installs a private copy into
`C:\bsm\tools\dotnet`.

## IIS Reverse Proxy

Install the ASP.NET Core Hosting Bundle, then configure IIS with URL Rewrite and ARR as a reverse proxy to the Kestrel endpoint, for example `http://127.0.0.1:5000`.

Forward headers should preserve:

- `X-Forwarded-For`
- `X-Forwarded-Proto`
- `Host`

For Blazor Server/SignalR connections through IIS/ARR:

- Install the IIS WebSocket Protocol role service.
- Enable ARR proxying.
- Disable ARR disk cache for the proxy.
- Set ARR proxy timeout to a long-lived value such as `3600` seconds.
- Keep the application pool at `Maximum Worker Processes = 1`.
- Forward all paths, including `/_blazor` and `/hubs/server-updates`, to Kestrel.

The app disables Blazor Interactive Server WebSocket compression for IIS/ARR
compatibility. This avoids proxy-side `1006` closures seen immediately after a
successful WebSocket upgrade.
