using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private void LoadSettingsModel()
    {
        if (_server is null)
        {
            return;
        }

        _settings = new SettingsEditModel
        {
            Name = _server.Name,
            ProfileName = _server.ProfileName,
            InstallationDirectory = _server.InstallationDirectory,
            SteamCmdDirectory = _server.SteamCmdDirectory,
            ProfileDirectory = _server.ProfileDirectory,
            ConfigurationDirectory = _server.ConfigurationDirectory,
            Port = _server.Port,
            QueryPort = _server.QueryPort,
            RconPort = _server.RconPort,
            MaxPlayers = _server.MaxPlayers,
            CpuAffinity = _server.CpuAffinity,
            ProcessPriority = _server.ProcessPriority,
            AutoRestart = _server.AutoRestart,
            AutoUpdate = _server.AutoUpdate,
            ModKeySyncMode = _server.ModKeySyncMode,
            CustomKeysDirectory = _server.CustomKeysDirectory ?? Path.Combine(_server.InstallationDirectory, "keys"),
            StartupParameters = _server.StartupParameters,
            CreateMissingDirectories = true
        };
        _settingsError = null;
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await SettingsService.UpdateAsync(Id, new ServerSettingsUpdateRequest(
                _settings.Name,
                _settings.ProfileName,
                _settings.InstallationDirectory,
                _settings.SteamCmdDirectory,
                _settings.ProfileDirectory,
                _settings.ConfigurationDirectory,
                _settings.Port,
                _settings.QueryPort,
                _settings.RconPort,
                _settings.MaxPlayers,
                _settings.CpuAffinity,
                _settings.ProcessPriority,
                _settings.AutoRestart,
                _settings.AutoUpdate,
                _settings.ModKeySyncMode,
                _settings.CustomKeysDirectory,
                _settings.StartupParameters,
                _settings.CreateMissingDirectories), null, CancellationToken.None);

            Snackbar.Add("Server settings saved.", Severity.Success);
            _settingsError = null;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _settingsError = ex.Message;
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task UseGlobalSteamCmdDirectoryAsync()
    {
        try
        {
            await SettingsService.UseGlobalSteamCmdDirectoryAsync(Id, _globalSteamCmdDirectory, null, CancellationToken.None);
            Snackbar.Add("Server now uses the global SteamCMD folder.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private static string GetModKeySyncModeHelp(ModKeySyncMode mode) => mode switch
    {
        ModKeySyncMode.SymbolicLink => "Sync creates file symbolic links in the selected keys folder. This avoids duplicate key files but can require elevated privileges on Windows.",
        ModKeySyncMode.WindowsDirectoryJunction => "Sync creates one junction per mod keys folder under the selected keys folder. This is only supported on Windows.",
        ModKeySyncMode.DirectFolderReference => "Sync uses the custom keys directory as the authoritative keys folder. Existing files are left untouched.",
        _ => "Sync copies enabled mod .bikey files into the selected keys folder."
    };
}
