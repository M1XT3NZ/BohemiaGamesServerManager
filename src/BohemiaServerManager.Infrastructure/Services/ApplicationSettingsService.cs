using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ApplicationSettingsService(ApplicationDbContext dbContext)
{
    private const string ServerRootKey = "paths:server-root";
    private const string SteamCmdDirectoryKey = "paths:steamcmd-directory";

    public async Task<string> GetServerRootAsync(CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == ServerRootKey, cancellationToken);

        return string.IsNullOrWhiteSpace(setting?.Value)
            ? GetDefaultServerRoot()
            : Path.GetFullPath(setting.Value);
    }

    public async Task SetServerRootAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
        {
            throw new InvalidOperationException("Default server folder must be an absolute path.");
        }

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(fullPath);
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == ServerRootKey, cancellationToken);
        if (setting is null)
        {
            dbContext.ApplicationSettings.Add(new ApplicationSetting
            {
                Key = ServerRootKey,
                Value = fullPath
            });
        }
        else
        {
            setting.Value = fullPath;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<string> GetSteamCmdDirectoryAsync(CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == SteamCmdDirectoryKey, cancellationToken);

        return string.IsNullOrWhiteSpace(setting?.Value)
            ? Path.Combine(await GetServerRootAsync(cancellationToken), "steamcmd")
            : Path.GetFullPath(setting.Value);
    }

    public async Task SetSteamCmdDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
        {
            throw new InvalidOperationException("SteamCMD folder must be an absolute path.");
        }

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(fullPath);
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == SteamCmdDirectoryKey, cancellationToken);
        if (setting is null)
        {
            dbContext.ApplicationSettings.Add(new ApplicationSetting
            {
                Key = SteamCmdDirectoryKey,
                Value = fullPath
            });
        }
        else
        {
            setting.Value = fullPath;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public string GetServerPath(string serverRoot, params string[] parts) =>
        Path.GetFullPath(Path.Combine([serverRoot, .. parts]));

    public static string GetDefaultServerRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(appData, "BohemiaServerManager");
        }

        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var basePath = string.IsNullOrWhiteSpace(xdgDataHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : xdgDataHome;

        return Path.Combine(basePath, "bohemia-server-manager");
    }
}
