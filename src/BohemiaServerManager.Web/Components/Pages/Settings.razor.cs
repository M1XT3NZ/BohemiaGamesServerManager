using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using BohemiaServerManager.Web.Components.Shared;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using MudBlazor;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text;

namespace BohemiaServerManager.Web.Components.Pages;

public partial class Settings
{
    private bool _useAnonymousSteamLogin = true;
    private string _steamLoginName = "";
    private string? _steamPassword;
    private string? _steamGuardCode;
    private string _serverRoot = "";
    private string _steamCmdDirectory = "";
    private bool _passwordConfigured;
    private bool _testingSteamLogin;
    private bool _steamGuardPromptActive;
    private DateTimeOffset? _sessionValidatedAt;
    private string? _sessionDirectory;
    private int _serversUsingDifferentSteamCmd;
    private int _steamRetryAttempts = SteamCmdRetrySettings.Default.MaximumAttempts;
    private int _steamRetryDelaySeconds = SteamCmdRetrySettings.Default.RetryDelaySeconds;
    private int _logRetentionDays = ServerLogRetentionSettings.Default.RetentionDays;
    private long _logRetentionMegabytes = ServerLogRetentionSettings.Default.MaximumRetainedBytes / 1024 / 1024;
    private bool _discordNotificationsEnabled;
    private string _discordWebhookUrl = "";
    private string _discordUsername = DiscordNotificationSettings.Default.Username;
    private string? _discordAvatarUrl;
    private bool _testingDiscordNotification;
    private TaskCompletionSource<string>? _steamGuardCodeCompletion;
    private List<SteamCmdOutput> _steamTestLines = [];

    private string SteamLoginStatus => _useAnonymousSteamLogin ? "Anonymous" : _steamLoginName;
    private string SteamSessionStatusText => _sessionValidatedAt is null
        ? "Not validated"
        : $"{_sessionValidatedAt.Value.LocalDateTime:g}";
    private string SteamGuardPromptText => _testingSteamLogin
        ? "If SteamCMD is waiting for Steam Guard, enter the email code and submit it here. Mobile approval may also complete the login."
        : _steamGuardPromptActive
            ? "Steam Guard is required. Enter the emailed code, then test the login again. Mobile approval can also complete the login."
            : "Use this when Steam sends an email code during login testing. Leave it blank unless Steam asks for it.";
    private string ManagerExecutablePath => System.Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "BohemiaServerManager.Web.exe" : "BohemiaServerManager.Web");
    private string ServiceContentRoot => HostEnvironment.ContentRootPath;
    private string WindowsServiceInstallCommand => $"sc.exe create BohemiaServerManager binPath= \"{ManagerExecutablePath} --contentRoot {ServiceContentRoot} --urls http://0.0.0.0:5230\" start= auto DisplayName= \"Bohemia Server Manager\"";
    private string WindowsServiceUninstallCommand => "sc.exe stop BohemiaServerManager\r\nsc.exe delete BohemiaServerManager";
    private string SystemdServiceFile => $$"""
        [Unit]
        Description=Bohemia Server Manager
        After=network-online.target
        Wants=network-online.target

        [Service]
        WorkingDirectory={{ServiceContentRoot}}
        ExecStart={{ManagerExecutablePath}} --urls http://0.0.0.0:5230
        Restart=always
        RestartSec=10
        User=bohemia
        Environment=ASPNETCORE_ENVIRONMENT=Production

        [Install]
        WantedBy=multi-user.target
        """;
    private string SystemdInstallCommands => """
        sudo install -m 0644 bohemia-server-manager.service /etc/systemd/system/bohemia-server-manager.service
        sudo systemctl daemon-reload
        sudo systemctl enable bohemia-server-manager
        sudo systemctl start bohemia-server-manager
        sudo systemctl status bohemia-server-manager
        """;

    protected override async Task OnInitializedAsync()
    {
        var credentials = await SteamCredentialStore.GetAsync(CancellationToken.None);
        _useAnonymousSteamLogin = string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase);
        _steamLoginName = _useAnonymousSteamLogin ? "" : credentials.LoginName;
        _passwordConfigured = !string.IsNullOrWhiteSpace(credentials.Password);
        _webApiKeyConfigured = !string.IsNullOrWhiteSpace(await SteamCredentialStore.GetWebApiKeyAsync(CancellationToken.None));
        _serverRoot = await AppSettings.GetServerRootAsync(CancellationToken.None);
        _steamCmdDirectory = await AppSettings.GetSteamCmdDirectoryAsync(CancellationToken.None);
        var retrySettings = await AppSettings.GetSteamCmdRetrySettingsAsync(CancellationToken.None);
        _steamRetryAttempts = retrySettings.NormalizedMaximumAttempts;
        _steamRetryDelaySeconds = retrySettings.NormalizedRetryDelaySeconds;
        var logSettings = await AppSettings.GetLogRetentionSettingsAsync(CancellationToken.None);
        _logRetentionDays = logSettings.NormalizedRetentionDays;
        _logRetentionMegabytes = logSettings.NormalizedMaximumRetainedBytes / 1024 / 1024;
        var discordSettings = await AppSettings.GetDiscordNotificationSettingsAsync(CancellationToken.None);
        _discordNotificationsEnabled = discordSettings.Enabled;
        _discordWebhookUrl = discordSettings.WebhookUrl;
        _discordUsername = discordSettings.Username;
        _discordAvatarUrl = discordSettings.AvatarUrl;
        await LoadSteamSessionStatusAsync();
        await LoadSteamCmdMismatchCountAsync();
    }

    private async Task SaveAsync()
    {
        if (!_useAnonymousSteamLogin && string.IsNullOrWhiteSpace(_steamLoginName))
        {
            Snackbar.Add("Steam username is required unless anonymous login is enabled.", Severity.Warning);
            return;
        }

        try
        {
            await SteamCredentialStore.SetAsync(
                _useAnonymousSteamLogin ? "anonymous" : _steamLoginName,
                _useAnonymousSteamLogin ? null : _steamPassword,
                CancellationToken.None);
            await SteamCredentialStore.SetSteamGuardCodeAsync(
                _useAnonymousSteamLogin ? null : _steamGuardCode,
                CancellationToken.None);
            await AppSettings.SetSteamCmdDirectoryAsync(_steamCmdDirectory, CancellationToken.None);
            await AppSettings.SetSteamCmdRetrySettingsAsync(
                new SteamCmdRetrySettings(_steamRetryAttempts, _steamRetryDelaySeconds),
                CancellationToken.None);
            _steamPassword = null;
            _steamGuardCode = null;
            await ReloadCredentialStatusAsync();
            await LoadSteamCmdMismatchCountAsync();
            Snackbar.Add("SteamCMD settings saved.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task SaveServerRootAsync()
    {
        try
        {
            await AppSettings.SetServerRootAsync(_serverRoot, CancellationToken.None);
            await AppSettings.SetSteamCmdDirectoryAsync(_steamCmdDirectory, CancellationToken.None);
            _serverRoot = await AppSettings.GetServerRootAsync(CancellationToken.None);
            _steamCmdDirectory = await AppSettings.GetSteamCmdDirectoryAsync(CancellationToken.None);
            await LoadSteamCmdMismatchCountAsync();
            Snackbar.Add("Storage settings saved.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task SaveLogRetentionAsync()
    {
        try
        {
            await AppSettings.SetLogRetentionSettingsAsync(
                new ServerLogRetentionSettings(_logRetentionDays, _logRetentionMegabytes * 1024 * 1024),
                CancellationToken.None);
            Snackbar.Add("Log retention settings saved.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private void ResetServerRoot()
    {
        _serverRoot = ApplicationSettingsService.GetDefaultServerRoot();
        _steamCmdDirectory = ApplicationSettingsService.GetDefaultSteamCmdDirectory();
    }

    private string _webApiKey = "";
    private bool _webApiKeyConfigured;

    private async Task SaveWebApiKeyAsync()
    {
        if (string.IsNullOrWhiteSpace(_webApiKey))
        {
            Snackbar.Add(_webApiKeyConfigured ? "Saved key kept." : "Enter a Steam Web API key first.", Severity.Info);
            return;
        }

        try
        {
            await SteamCredentialStore.SetWebApiKeyAsync(_webApiKey, CancellationToken.None);
            _webApiKey = "";
            _webApiKeyConfigured = true;
            Snackbar.Add("Steam Web API key saved.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task RemoveWebApiKeyAsync()
    {
        await SteamCredentialStore.SetWebApiKeyAsync(null, CancellationToken.None);
        _webApiKey = "";
        _webApiKeyConfigured = false;
        Snackbar.Add("Steam Web API key removed. Steam Workshop search is off until you add a key.", Severity.Info);
    }

    private async Task SaveDiscordNotificationsAsync()
    {
        try
        {
            await AppSettings.SetDiscordNotificationSettingsAsync(
                new DiscordNotificationSettings(
                    _discordNotificationsEnabled,
                    _discordWebhookUrl,
                    _discordUsername,
                    _discordAvatarUrl),
                CancellationToken.None);
            Snackbar.Add("Notification settings saved.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task TestDiscordNotificationAsync()
    {
        _testingDiscordNotification = true;
        try
        {
            await SaveDiscordNotificationsAsync();
            var result = await Notifications.SendDiscordTestAsync(CancellationToken.None);
            Snackbar.Add(result.Message, result.Succeeded ? Severity.Success : Severity.Error, options => options.RequireInteraction = !result.Succeeded);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
        finally
        {
            _testingDiscordNotification = false;
        }
    }

    private async Task TestSteamLoginAsync()
    {
        if (_useAnonymousSteamLogin)
        {
            Snackbar.Add("Anonymous SteamCMD login does not need a session test.", Severity.Info);
            return;
        }

        _testingSteamLogin = true;
        _steamTestLines = [];
        _steamGuardPromptActive = true;
        _steamGuardCodeCompletion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await SteamCredentialStore.SetAsync(_steamLoginName, _steamPassword, CancellationToken.None);
            await AppSettings.SetSteamCmdDirectoryAsync(_steamCmdDirectory, CancellationToken.None);
            var credentials = await SteamCredentialStore.GetAsync(CancellationToken.None);
            if (string.IsNullOrWhiteSpace(credentials.Password))
            {
                _steamGuardPromptActive = false;
                Snackbar.Add("A Steam password is required for the first login test.", Severity.Warning);
                return;
            }

            var failed = false;
            var request = new SteamCmdLoginTestRequest(
                _steamCmdDirectory,
                credentials.LoginName,
                credentials.Password,
                _steamGuardCode,
                async cancellationToken => await WaitForSteamGuardCodeAsync(cancellationToken));
            var steamGuardRequired = false;
            await foreach (var output in SteamCmd.TestLoginAsync(request, CancellationToken.None))
            {
                _steamTestLines.Add(output);
                var failure = SteamCmdOutputClassifier.Classify(output.Line);
                if (failure?.Kind == SteamCmdFailureKind.SteamGuardRequired)
                {
                    steamGuardRequired = true;
                    _steamGuardPromptActive = true;
                }

                failed |= output.IsError && failure?.Kind != SteamCmdFailureKind.SteamGuardRequired;
                await InvokeAsync(StateHasChanged);
            }

            if (steamGuardRequired && string.IsNullOrWhiteSpace(_steamGuardCode))
            {
                await SteamCredentialStore.InvalidateSessionAsync(CancellationToken.None);
                _steamGuardPromptActive = true;
                Snackbar.Add("Steam sent a Steam Guard code. Enter the code and test the login again.", Severity.Warning);
                return;
            }

            if (failed)
            {
                await SteamCredentialStore.InvalidateSessionAsync(CancellationToken.None);
                Snackbar.Add("SteamCMD login test failed. Check the output and try again.", Severity.Error, options => options.RequireInteraction = true);
            }
            else
            {
                await SteamCredentialStore.MarkSessionValidatedAsync(credentials.LoginName, _steamCmdDirectory, CancellationToken.None);
                Snackbar.Add("SteamCMD login validated. Updates will use the cached session for this folder.", Severity.Success);
                _steamGuardPromptActive = false;
            }

            _steamPassword = null;
            if (!failed)
            {
                _steamGuardCode = null;
            }

            await ReloadCredentialStatusAsync();
        }
        catch (Exception ex)
        {
            await SteamCredentialStore.InvalidateSessionAsync(CancellationToken.None);
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
        finally
        {
            _steamGuardCodeCompletion?.TrySetResult(string.Empty);
            _steamGuardCodeCompletion = null;
            _testingSteamLogin = false;
        }
    }

    private async Task<string> WaitForSteamGuardCodeAsync(CancellationToken cancellationToken)
    {
        _steamGuardPromptActive = true;
        await InvokeAsync(StateHasChanged);
        _steamGuardCodeCompletion ??= new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<string>)state!).TrySetCanceled(),
            _steamGuardCodeCompletion);
        return await _steamGuardCodeCompletion.Task;
    }

    private Task SubmitSteamGuardCodeToRunningTestAsync()
    {
        if (_steamGuardCodeCompletion is null)
        {
            Snackbar.Add("No running SteamCMD login test is waiting for a code.", Severity.Info);
            return Task.CompletedTask;
        }

        if (string.IsNullOrWhiteSpace(_steamGuardCode))
        {
            Snackbar.Add("Enter the Steam Guard code first.", Severity.Warning);
            return Task.CompletedTask;
        }

        _steamGuardCodeCompletion.TrySetResult(_steamGuardCode);
        Snackbar.Add("Steam Guard code sent to SteamCMD.", Severity.Info);
        return Task.CompletedTask;
    }

    private async Task ReloadCredentialStatusAsync()
    {
        var credentials = await SteamCredentialStore.GetAsync(CancellationToken.None);
        _useAnonymousSteamLogin = string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase);
        _steamLoginName = _useAnonymousSteamLogin ? "" : credentials.LoginName;
        _passwordConfigured = !string.IsNullOrWhiteSpace(credentials.Password);
        await LoadSteamSessionStatusAsync();
    }

    private async Task LoadSteamSessionStatusAsync()
    {
        var session = await SteamCredentialStore.GetSessionStatusAsync(CancellationToken.None);
        _sessionValidatedAt = session.ValidatedAt;
        _sessionDirectory = session.SteamCmdDirectory;
        if (!string.IsNullOrWhiteSpace(_sessionDirectory)
            && !string.Equals(Path.GetFullPath(_sessionDirectory), Path.GetFullPath(_steamCmdDirectory), StringComparison.OrdinalIgnoreCase))
        {
            _sessionValidatedAt = null;
        }
    }

    private async Task LoadSteamCmdMismatchCountAsync()
    {
        var servers = await DbContext.GameServers.AsNoTracking().Select(x => x.SteamCmdDirectory).ToListAsync();
        var globalPath = Path.GetFullPath(_steamCmdDirectory);
        _serversUsingDifferentSteamCmd = servers.Count(x => !string.Equals(Path.GetFullPath(x), globalPath, StringComparison.OrdinalIgnoreCase));
    }

    private async Task UseGlobalSteamCmdForAllAsync()
    {
        try
        {
            await AppSettings.SetSteamCmdDirectoryAsync(_steamCmdDirectory, CancellationToken.None);
            _steamCmdDirectory = await AppSettings.GetSteamCmdDirectoryAsync(CancellationToken.None);
            var changed = await ServerSettings.UseGlobalSteamCmdDirectoryForAllAsync(_steamCmdDirectory, null, CancellationToken.None);
            await LoadSteamCmdMismatchCountAsync();
            Snackbar.Add(changed == 0 ? "All idle servers already use the global SteamCMD folder." : $"Updated {DisplayNames.Count(changed, "server")}.", changed == 0 ? Severity.Info : Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task CopyAsync(string value)
    {
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", value);
            Snackbar.Add("Copied.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"Copy failed: {ex.Message}", Severity.Error, options => options.RequireInteraction = true);
        }
    }
}
