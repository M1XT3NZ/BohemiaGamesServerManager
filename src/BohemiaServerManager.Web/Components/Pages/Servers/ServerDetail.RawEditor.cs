using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private const int RawConfigurationTabIndex = 1;
    private int _configurationTabIndex;
    private ElementReference _configurationEditorElement;
    private IJSObjectReference? _configurationEditorModule;
    private DotNetObjectReference<ServerDetail>? _configurationEditorReference;
    private bool _configurationEditorCreated;
    private bool _configurationEditorSyncPending;
    private string? _configurationEditorError;

    private string ConfigurationEditorLanguage =>
        _server?.ConfigurationFileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true || IsReforger
            ? "json"
            : "cfg";

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_disposed || !string.IsNullOrWhiteSpace(_configurationEditorError))
        {
            return;
        }

        if (_configurationTabIndex == RawConfigurationTabIndex && (!_configurationEditorCreated || _configurationEditorSyncPending))
        {
            await EnsureConfigurationEditorAsync();
        }
    }

    private async Task EnsureConfigurationEditorAsync()
    {
        try
        {
            _configurationEditorModule ??= await JS.InvokeAsync<IJSObjectReference>("import", "./config-editor.js");
            _configurationEditorReference ??= DotNetObjectReference.Create(this);

            if (!_configurationEditorCreated)
            {
                _configurationEditorCreated = await _configurationEditorModule.InvokeAsync<bool>(
                    "create",
                    _configurationEditorElement,
                    _configurationEditorReference,
                    _configurationText,
                    ConfigurationEditorLanguage);
            }
            else
            {
                await _configurationEditorModule.InvokeVoidAsync("setLanguage", _configurationEditorElement, ConfigurationEditorLanguage);
                await _configurationEditorModule.InvokeVoidAsync("setValue", _configurationEditorElement, _configurationText);
            }

            _configurationEditorSyncPending = false;
        }
        catch (JSException ex)
        {
            _configurationEditorError = ex.Message;
            _configurationEditorSyncPending = false;
            Snackbar.Add("Enhanced editor failed to load. Using basic editor fallback.", Severity.Warning);
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ReadConfigurationEditorTextAsync()
    {
        if (!_configurationEditorCreated || _configurationEditorModule is null || !string.IsNullOrWhiteSpace(_configurationEditorError))
        {
            return;
        }

        _configurationText = await _configurationEditorModule.InvokeAsync<string>("getValue", _configurationEditorElement);
    }

    private async Task SyncConfigurationEditorAsync()
    {
        _configurationEditorSyncPending = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task OpenConfigurationEditorSearchAsync()
    {
        if (!_configurationEditorCreated || _configurationEditorModule is null)
        {
            await EnsureConfigurationEditorAsync();
        }

        if (_configurationEditorCreated && _configurationEditorModule is not null)
        {
            await _configurationEditorModule.InvokeVoidAsync("openSearch", _configurationEditorElement);
        }
    }

    [JSInvokable]
    public Task ConfigurationEditorChanged(string value)
    {
        _configurationText = value;
        return Task.CompletedTask;
    }

    private async ValueTask DisposeConfigurationEditorAsync()
    {
        try
        {
            if (_configurationEditorCreated && _configurationEditorModule is not null)
            {
                await _configurationEditorModule.InvokeVoidAsync("destroy", _configurationEditorElement);
            }

            if (_configurationEditorModule is not null)
            {
                await _configurationEditorModule.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
        }

        _configurationEditorReference?.Dispose();
        _configurationEditorCreated = false;
    }
}
