using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamCredentialStore(ApplicationDbContext dbContext, IDataProtectionProvider dataProtectionProvider)
    : ISteamCredentialStore
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector("BohemiaServerManager.SteamCredentials.v1");

    public async Task<SteamCredentials> GetAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var loginName = await GetValueAsync(LoginKey(serverId), cancellationToken);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new SteamCredentials("anonymous", null);
        }

        var protectedPassword = await GetValueAsync(PasswordKey(serverId), cancellationToken);
        var password = string.IsNullOrWhiteSpace(protectedPassword) ? null : _protector.Unprotect(protectedPassword);
        return new SteamCredentials(loginName, password);
    }

    public async Task SetAsync(Guid serverId, string loginName, string? password, CancellationToken cancellationToken)
    {
        var normalizedLogin = string.IsNullOrWhiteSpace(loginName) ? "anonymous" : loginName.Trim();
        await UpsertAsync(LoginKey(serverId), normalizedLogin, isSecret: false, cancellationToken);

        if (string.Equals(normalizedLogin, "anonymous", StringComparison.OrdinalIgnoreCase))
        {
            await DeleteAsync(PasswordKey(serverId), cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(password))
        {
            await UpsertAsync(PasswordKey(serverId), _protector.Protect(password), isSecret: true, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<string?> GetValueAsync(string key, CancellationToken cancellationToken) =>
        await dbContext.ApplicationSettings
            .Where(x => x.Key == key)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task UpsertAsync(string key, string value, bool isSecret, CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (setting is null)
        {
            dbContext.ApplicationSettings.Add(new ApplicationSetting { Key = key, Value = value, IsSecretReference = isSecret });
            return;
        }

        setting.Value = value;
        setting.IsSecretReference = isSecret;
    }

    private async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var setting = await dbContext.ApplicationSettings.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (setting is not null)
        {
            dbContext.ApplicationSettings.Remove(setting);
        }
    }

    private static string LoginKey(Guid serverId) => $"server:{serverId}:steamcmd:login";
    private static string PasswordKey(Guid serverId) => $"server:{serverId}:steamcmd:password";
}
