using System.Text;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace BohemiaServerManager.Tests;

public sealed class SteamCredentialStoreTests
{
    [Fact]
    public async Task SetAsync_stores_login_and_protected_password_per_server()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var store = new SteamCredentialStore(db, new PrefixDataProtectionProvider());

        await store.SetAsync("steam-user", "secret-password", CancellationToken.None);
        var credentials = await store.GetAsync(CancellationToken.None);

        credentials.LoginName.Should().Be("steam-user");
        credentials.Password.Should().Be("secret-password");
        db.ApplicationSettings.Single(x => x.Key.EndsWith(":password")).Value.Should().NotBe("secret-password");
    }

    [Fact]
    public async Task ConsumeSteamGuardCodeAsync_returns_code_once_and_removes_it()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var store = new SteamCredentialStore(db, new PrefixDataProtectionProvider());

        await store.SetSteamGuardCodeAsync("A1B2C", CancellationToken.None);

        var first = await store.ConsumeSteamGuardCodeAsync(CancellationToken.None);
        var second = await store.ConsumeSteamGuardCodeAsync(CancellationToken.None);

        first.Should().Be("A1B2C");
        second.Should().BeNull();
        db.ApplicationSettings.Should().NotContain(x => x.Key.Contains("steamguard", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Session_status_is_tied_to_login_and_cleared_when_credentials_change()
    {
        var steamCmd = Path.Combine(Path.GetTempPath(), "bsm-steam-session-tests", Guid.NewGuid().ToString("N"));
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var store = new SteamCredentialStore(db, new PrefixDataProtectionProvider());

        await store.SetAsync("steam-user", "secret-password", CancellationToken.None);
        await store.MarkSessionValidatedAsync("steam-user", steamCmd, CancellationToken.None);

        var status = await store.GetSessionStatusAsync(CancellationToken.None);
        status.LoginName.Should().Be("steam-user");
        status.SteamCmdDirectory.Should().Be(Path.GetFullPath(steamCmd));
        status.ValidatedAt.Should().NotBeNull();

        await store.SetAsync("steam-user", "new-password", CancellationToken.None);

        status = await store.GetSessionStatusAsync(CancellationToken.None);
        status.ValidatedAt.Should().BeNull();
        status.SteamCmdDirectory.Should().BeNull();
    }

    [Fact]
    public async Task Missing_data_protection_key_discards_stale_secrets_and_session()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.ApplicationSettings.AddRange(
            new() { Key = "steamcmd:login", Value = "steam-user" },
            new() { Key = "steamcmd:password", Value = "orphaned-password", IsSecretReference = true },
            new() { Key = "steamcmd:steamguard-code", Value = "orphaned-code", IsSecretReference = true },
            new() { Key = "steamcmd:session-login", Value = "steam-user" },
            new() { Key = "steamcmd:session-directory", Value = @"C:\steamcmd" },
            new() { Key = "steamcmd:session-validated-at", Value = DateTimeOffset.UtcNow.ToString("O") });
        await db.SaveChangesAsync();
        var store = new SteamCredentialStore(db, new MissingKeyDataProtectionProvider());

        var credentials = await store.GetAsync(CancellationToken.None);
        var steamGuardCode = await store.ConsumeSteamGuardCodeAsync(CancellationToken.None);

        credentials.LoginName.Should().Be("steam-user");
        credentials.Password.Should().BeNull();
        steamGuardCode.Should().BeNull();
        db.ApplicationSettings.Should().NotContain(x => x.Key == "steamcmd:password");
        db.ApplicationSettings.Should().NotContain(x => x.Key == "steamcmd:steamguard-code");
        db.ApplicationSettings.Should().NotContain(x => x.Key.StartsWith("steamcmd:session-"));
    }

    private sealed class PrefixDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => new PrefixDataProtector();
    }

    private sealed class PrefixDataProtector : IDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;

        public byte[] Protect(byte[] plaintext)
        {
            var protectedText = "protected:" + Encoding.UTF8.GetString(plaintext);
            return Encoding.UTF8.GetBytes(protectedText);
        }

        public byte[] Unprotect(byte[] protectedData)
        {
            var protectedText = Encoding.UTF8.GetString(protectedData);
            return Encoding.UTF8.GetBytes(protectedText["protected:".Length..]);
        }
    }

    private sealed class MissingKeyDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => new MissingKeyDataProtector();
    }

    private sealed class MissingKeyDataProtector : IDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;
        public byte[] Protect(byte[] plaintext) => plaintext;
        public byte[] Unprotect(byte[] protectedData) =>
            throw new CryptographicException("The referenced key was not found in the key ring.");
    }
}
