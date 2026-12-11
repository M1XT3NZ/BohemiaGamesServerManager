using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Web.Components.Shared;
using Microsoft.JSInterop;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
            Snackbar.Add("Command completed.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task SaveSteamGuardCodeAsync()
    {
        try
        {
            await SteamCredentialStore.SetSteamGuardCodeAsync(_steamGuardCode, CancellationToken.None);
            _steamGuardCode = null;
            Snackbar.Add("Steam Guard code saved for the next update.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task CancelUpdateAsync()
    {
        try
        {
            var cancelled = await Commands.CancelUpdateAsync(Id, null, CancellationToken.None);
            Snackbar.Add(cancelled ? "Update cancellation requested." : "No running update was found.", cancelled ? Severity.Warning : Severity.Info);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task DeleteAsync()
    {
        try
        {
            await Commands.DeleteAsync(Id, null, CancellationToken.None);
            Snackbar.Add("Server and owned files deleted.", Severity.Success);
            Navigation.NavigateTo("servers");
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private void CancelDelete()
    {
        _confirmDelete = false;
        _deleteConfirmation = "";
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

    private string GetLatestOperationAttentionText() =>
        OperationDisplayHelpers.GetAttentionText(_latestOperation);

    private static string GetReforgerScenarioLabel(ReforgerScenarioPresetModel scenario)
    {
        var playerCount = scenario.PlayerCount is null ? "" : $" ({scenario.PlayerCount} players)";
        return $"{scenario.AddonName} - {scenario.Name}{playerCount}";
    }
}
