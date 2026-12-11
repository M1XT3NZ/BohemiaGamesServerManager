using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamCredentialStore(
    ApplicationDbContext dbContext,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<SteamCredentialStore>? logger = null)
    : ISteamCredentialStore
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector("BohemiaServerManager.SteamCredentials.v1");

    public async Task<SteamCredentials> GetAsync(CancellationToken cancellationToken)
    {
        var loginName = await GetValueAsync(LoginKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new SteamCredentials("anonymous", null);
        }

        var protectedPassword = await GetValueAsync(PasswordKey, cancellationToken);
        var password = string.IsNullOrWhiteSpace(protectedPassword)
            ? null
            : await UnprotectOrDiscardAsync(PasswordKey, protectedPassword, invalidateSession: true, cancellationToken);
        return new SteamCredentials(loginName, password);
    }

    public async Task SetAsync(string loginName, string? password, CancellationToken cancellationToken)
    {
        var normalizedLogin = string.IsNullOrWhiteSpace(loginName) ? "anonymous" : loginName.Trim();
        var current = await GetAsync(cancellationToken);
        var credentialsChanged = !string.Equals(current.LoginName, normalizedLogin, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(password);

        await UpsertAsync(LoginKey, normalizedLogin, isSecret: false, cancellationToken);

        if (string.Equals(normalizedLogin, "anonymous", StringComparison.OrdinalIgnoreCase))
        {
            await DeleteAsync(PasswordKey, cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(password))
        {
            await UpsertAsync(PasswordKey, _protector.Protect(password), isSecret: true, cancellationToken);
        }

        if (credentialsChanged)
        {
            await DeleteAsync(SessionLoginKey, cancellationToken);
            await DeleteAsync(SessionDirectoryKey, cancellationToken);
            await DeleteAsync(SessionValidatedAtKey, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SetSteamGuardCodeAsync(string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            await DeleteAsync(SteamGuardCodeKey, cancellationToken);
        }
        else
        {
            await UpsertAsync(SteamGuardCodeKey, _protector.Protect(code.Trim()), isSecret: true, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<string?> ConsumeSteamGuardCodeAsync(CancellationToken cancellationToken)
    {
        var protectedCode = await GetValueAsync(SteamGuardCodeKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(protectedCode))
        {
            return null;
        }

        var code = await UnprotectOrDiscardAsync(
            SteamGuardCodeKey,
            protectedCode,
            invalidateSession: false,
            cancellationToken);
        if (code is null)
        {
            return null;
        }

        await DeleteAsync(SteamGuardCodeKey, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return code;
    }

    public async Task<SteamSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken)
    {
        var credentials = await GetAsync(cancellationToken);
        var loginName = await GetValueAsync(SessionLoginKey, cancellationToken);
        var directory = await GetValueAsync(SessionDirectoryKey, cancellationToken);
        var validatedAtValue = await GetValueAsync(SessionValidatedAtKey, cancellationToken);

        if (string.IsNullOrWhiteSpace(loginName)
            || string.IsNullOrWhiteSpace(directory)
            || !string.Equals(loginName, credentials.LoginName, StringComparison.OrdinalIgnoreCase)
            || !DateTimeOffset.TryParse(validatedAtValue, out var validatedAt))
        {
            return new SteamSessionStatus(credentials.LoginName, null, null);
        }

        return new SteamSessionStatus(credentials.LoginName, Path.GetFullPath(directory), validatedAt);
    }

    public async Task MarkSessionValidatedAsync(string loginName, string steamCmdDirectory, CancellationToken cancellationToken)
    {
        await UpsertAsync(SessionLoginKey, loginName.Trim(), isSecret: false, cancellationToken);
        await UpsertAsync(SessionDirectoryKey, Path.GetFullPath(steamCmdDirectory), isSecret: false, cancellationToken);
        await UpsertAsync(SessionValidatedAtKey, DateTimeOffset.UtcNow.ToString("O"), isSecret: false, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task InvalidateSessionAsync(CancellationToken cancellationToken)
    {
        await DeleteAsync(SessionLoginKey, cancellationToken);
        await DeleteAsync(SessionDirectoryKey, cancellationToken);
        await DeleteAsync(SessionValidatedAtKey, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<string?> GetWebApiKeyAsync(CancellationToken cancellationToken)
    {
        var protectedKey = await GetValueAsync(WebApiKeyKey, cancellationToken);
        return string.IsNullOrWhiteSpace(protectedKey)
            ? null
            : await UnprotectOrDiscardAsync(WebApiKeyKey, protectedKey, invalidateSession: false, cancellationToken);
    }

    public async Task SetWebApiKeyAsync(string? webApiKey, CancellationToken cancellationToken)
    {
        var trimmed = webApiKey?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            await DeleteAsync(WebApiKeyKey, cancellationToken);
        }
        else
        {
            if (trimmed.Length != 32 || !trimmed.All(Uri.IsHexDigit))
            {
                throw new InvalidOperationException("A Steam Web API key is 32 characters of 0-9 and A-F. Copy it from steamcommunity.com/dev/apikey.");
            }

            await UpsertAsync(WebApiKeyKey, _protector.Protect(trimmed), isSecret: true, cancellationToken);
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

    private async Task<string?> UnprotectOrDiscardAsync(
        string key,
        string protectedValue,
        bool invalidateSession,
        CancellationToken cancellationToken)
    {
        try
        {
            return _protector.Unprotect(protectedValue);
        }
        catch (CryptographicException ex)
        {
            logger?.LogWarning(ex, "Discarding {SecretKey} because its data protection key is unavailable.", key);
            await DeleteAsync(key, cancellationToken);
            if (invalidateSession)
            {
                await DeleteAsync(SessionLoginKey, cancellationToken);
                await DeleteAsync(SessionDirectoryKey, cancellationToken);
                await DeleteAsync(SessionValidatedAtKey, cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }
    }

    private const string LoginKey = "steamcmd:login";
    private const string PasswordKey = "steamcmd:password";
    private const string SteamGuardCodeKey = "steamcmd:steamguard-code";
    private const string SessionLoginKey = "steamcmd:session-login";
    private const string SessionDirectoryKey = "steamcmd:session-directory";
    private const string SessionValidatedAtKey = "steamcmd:session-validated-at";
    private const string WebApiKeyKey = "steam:web-api-key";
}
