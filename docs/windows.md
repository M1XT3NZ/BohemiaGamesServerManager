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

## IIS Reverse Proxy

Install the ASP.NET Core Hosting Bundle, then configure IIS with URL Rewrite and ARR as a reverse proxy to the Kestrel endpoint, for example `http://127.0.0.1:5000`.

Forward headers should preserve:

- `X-Forwarded-For`
- `X-Forwarded-Proto`
- `Host`
