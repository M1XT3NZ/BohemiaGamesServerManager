using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ApplicationSettingsService(ApplicationDbContext dbContext)
{
    private const string ServerRootKey = "paths:server-root";
    private const string SteamCmdDirectoryKey = "paths:steamcmd-directory";
    private const string SteamCmdRetrySettingsKey = "steamcmd:retry-settings";
    private const string LogRetentionSettingsKey = "logs:retention-settings";
    private const string DiscordNotificationSettingsKey = "notifications:discord";

    public async Task<string> GetServerRootAsync(CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == ServerRootKey, cancellationToken);

        return string.IsNullOrWhiteSpace(setting?.Value) || IsSystemProfilePath(setting.Value)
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

        if (!string.IsNullOrWhiteSpace(setting?.Value) && !IsSystemProfilePath(setting.Value))
        {
            return Path.GetFullPath(setting.Value);
        }

        return OperatingSystem.IsWindows()
            ? GetDefaultSteamCmdDirectory()
            : Path.Combine(await GetServerRootAsync(cancellationToken), "steamcmd");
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

    public async Task<SteamCmdRetrySettings> GetSteamCmdRetrySettingsAsync(CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == SteamCmdRetrySettingsKey, cancellationToken);

        if (string.IsNullOrWhiteSpace(setting?.Value))
        {
            return SteamCmdRetrySettings.Default;
        }

        try
        {
            return JsonSerializer.Deserialize<SteamCmdRetrySettings>(setting.Value) ?? SteamCmdRetrySettings.Default;
        }
        catch (JsonException)
        {
            return SteamCmdRetrySettings.Default;
        }
    }

    public async Task SetSteamCmdRetrySettingsAsync(SteamCmdRetrySettings settings, CancellationToken cancellationToken)
    {
        var normalized = new SteamCmdRetrySettings(settings.NormalizedMaximumAttempts, settings.NormalizedRetryDelaySeconds);
        var value = JsonSerializer.Serialize(normalized);
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == SteamCmdRetrySettingsKey, cancellationToken);
        if (setting is null)
        {
            dbContext.ApplicationSettings.Add(new ApplicationSetting
            {
                Key = SteamCmdRetrySettingsKey,
                Value = value
            });
        }
        else
        {
            setting.Value = value;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<ServerLogRetentionSettings> GetLogRetentionSettingsAsync(CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == LogRetentionSettingsKey, cancellationToken);

        if (string.IsNullOrWhiteSpace(setting?.Value))
        {
            return ServerLogRetentionSettings.Default;
        }

        try
        {
            return JsonSerializer.Deserialize<ServerLogRetentionSettings>(setting.Value) ?? ServerLogRetentionSettings.Default;
        }
        catch (JsonException)
        {
            return ServerLogRetentionSettings.Default;
        }
    }

    public async Task SetLogRetentionSettingsAsync(ServerLogRetentionSettings settings, CancellationToken cancellationToken)
    {
        var normalized = new ServerLogRetentionSettings(settings.NormalizedRetentionDays, settings.NormalizedMaximumRetainedBytes);
        var value = JsonSerializer.Serialize(normalized);
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == LogRetentionSettingsKey, cancellationToken);
        if (setting is null)
        {
            dbContext.ApplicationSettings.Add(new ApplicationSetting
            {
                Key = LogRetentionSettingsKey,
                Value = value
            });
        }
        else
        {
            setting.Value = value;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<DiscordNotificationSettings> GetDiscordNotificationSettingsAsync(CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == DiscordNotificationSettingsKey, cancellationToken);

        if (string.IsNullOrWhiteSpace(setting?.Value))
        {
            return DiscordNotificationSettings.Default;
        }

        try
        {
            return JsonSerializer.Deserialize<DiscordNotificationSettings>(setting.Value) ?? DiscordNotificationSettings.Default;
        }
        catch (JsonException)
        {
            return DiscordNotificationSettings.Default;
        }
    }

    public async Task SetDiscordNotificationSettingsAsync(DiscordNotificationSettings settings, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(settings.WebhookUrl)
            && (!Uri.TryCreate(settings.WebhookUrl, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")))
        {
            throw new InvalidOperationException("Discord webhook URL must be a valid HTTP or HTTPS URL.");
        }

        var normalized = new DiscordNotificationSettings(
            settings.Enabled,
            settings.WebhookUrl.Trim(),
            string.IsNullOrWhiteSpace(settings.Username) ? DiscordNotificationSettings.Default.Username : settings.Username.Trim(),
            string.IsNullOrWhiteSpace(settings.AvatarUrl) ? null : settings.AvatarUrl.Trim());
        var value = JsonSerializer.Serialize(normalized);
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == DiscordNotificationSettingsKey, cancellationToken);
        if (setting is null)
        {
            dbContext.ApplicationSettings.Add(new ApplicationSetting
            {
                Key = DiscordNotificationSettingsKey,
                Value = value
            });
        }
        else
        {
            setting.Value = value;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public string GetServerPath(string serverRoot, params string[] parts) =>
        Path.GetFullPath(Path.Combine([serverRoot, .. parts]));

    public static string GetDefaultServerRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(GetWindowsSystemDrive(), "servers");
        }

        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var basePath = string.IsNullOrWhiteSpace(xdgDataHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : xdgDataHome;

        return Path.Combine(basePath, "bohemia-server-manager");
    }

    public static string GetDefaultSteamCmdDirectory() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(GetWindowsSystemDrive(), "steamcmd")
            : Path.Combine(GetDefaultServerRoot(), "steamcmd");

    private static string GetWindowsSystemDrive() =>
        Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

    private static bool IsSystemProfilePath(string path)
    {
        var normalized = path.Replace('\\', '/').TrimEnd('/');
        return normalized.Contains(
            "/system32/config/systemprofile/",
            StringComparison.OrdinalIgnoreCase);
    }
}
