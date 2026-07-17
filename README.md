# Bohemia Server Manager

A self-hosted ASP.NET Core and Blazor Web App for managing dedicated Bohemia Interactive game servers on Windows and Linux.

Supported games:

- Arma 3
- Arma Reforger
- DayZ
- DayZ Experimental

## Current Phase

Phase 1 is implemented as a working foundation:

- Clean solution structure with Web, Core, Infrastructure, and Tests projects
- MudBlazor application shell with a dark-only, game-server-panel visual theme (violet accent)
- ASP.NET Core Identity authentication, roles, lockout, secure cookies, CSRF protection, and authorization policies
- EF Core database model with SQLite default and optional PostgreSQL provider
- Editable seeded game definitions
- Guided server creation
- Start, stop, restart, and update command services
- Safe process execution through `ProcessStartInfo.ArgumentList`
- SteamCMD download/update runner with output sanitization, operation locking, and global authenticated login settings
- Live console buffering and SignalR hub
- Background process monitoring and dashboard refresh
- Structured Serilog logging

Default first-run administrator:

- Username: `admin`
- Password: `admin1234`

Change this account immediately after first login.

On Windows, server storage defaults to `C:\servers` and SteamCMD defaults to
`C:\steamcmd`. Saved custom paths remain supported, and neither default depends on the
interactive user profile or the Windows service account's system profile.

## Development

Requirements:

- .NET SDK 10.0 or newer
- Windows 10+, Windows Server 2019+, or a modern Linux distribution

Run locally:

```powershell
dotnet restore
dotnet run --project src/BohemiaServerManager.Web
```

Run tests:

```powershell
dotnet test
```

## Database

SQLite is used by default:

```json
{
  "Database": { "Provider": "Sqlite" },
  "ConnectionStrings": {
    "DefaultConnection": "DataSource=Data\\app.db;Cache=Shared"
  }
}
```

For PostgreSQL:

```json
{
  "Database": { "Provider": "PostgreSQL" },
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Database=bsm;Username=bsm;Password=change-me"
  }
}
```

Use EF Core migrations before production schema changes:

```powershell
dotnet ef migrations add InitialCreate --project src/BohemiaServerManager.Infrastructure --startup-project src/BohemiaServerManager.Web
dotnet ef database update --project src/BohemiaServerManager.Infrastructure --startup-project src/BohemiaServerManager.Web
```

## Security Notes

- Run the manager under a dedicated operating-system account.
- Restrict approved server directories to the minimum required paths.
- Put the app behind HTTPS.
- Store Steam and RCON secrets outside normal log files.
- Rotate the default administrator password on first login.
- Use firewall rules to expose only the web port and required game ports.

## Documentation

See the `docs` directory for Windows, Linux, reverse proxy, Docker, backup, SteamCMD, troubleshooting, and theme customization guidance.
