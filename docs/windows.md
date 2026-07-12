# Windows Installation

Publish:

```powershell
dotnet publish src/BohemiaServerManager.Web -c Release -o C:\bsm\app
```

Create data directories:

```powershell
New-Item -ItemType Directory -Force C:\bsm\data, C:\bsm\logs, C:\servers, C:\steamcmd
```

Run as a Windows service:

```powershell
sc.exe create BohemiaServerManager binPath= "C:\bsm\app\BohemiaServerManager.Web.exe" start= auto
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
