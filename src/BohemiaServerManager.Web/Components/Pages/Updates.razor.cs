using System.Security.Claims;
using BohemiaServerManager.Infrastructure.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages;

public partial class Updates
{
    private readonly CancellationTokenSource _cts = new();
    private PeriodicTimer? _timer;
    private AppUpdateOverview? _overview;
    private AppUpdateAvailability? _available;
    private AppUpdateSource _source = AppUpdateSource.Branch;
    private bool _checking;
    private bool _requesting;
    private string? _checkError;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationState { get; set; }

    private bool IsBusy => _overview is { RequestPending: true } || _overview?.Status?.State == "Running";

    private bool CanRequest => _overview is { UpdaterInstalled: true } && !IsBusy && !_requesting && !_checking && _checkError is null;

    private string StatusText => _overview switch
    {
        { RequestPending: true } => "Queued",
        { Status: { } status } => status.State,
        _ => "No update has run yet"
    };

    private string StatusMessage => _overview switch
    {
        { RequestPending: true } => "Waiting for the updater task to pick up the request (up to a minute).",
        { Status: { } status } => status.Message,
        _ => ""
    };

    private string StatusCss => StatusText switch
    {
        "Failed" => "bsm-status-crashed",
        "Succeeded" => "bsm-status-running",
        "Queued" or "Running" => "bsm-status-updating",
        _ => ""
    };

    private string StatusDot => StatusText switch
    {
        "Failed" => "error",
        "Succeeded" => "online",
        "Queued" or "Running" => "busy",
        _ => "offline"
    };

    protected override async Task OnInitializedAsync()
    {
        await RefreshAsync();
        await CheckAsync();
        _timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        _ = PollAsync();
    }

    private async Task PollAsync()
    {
        try
        {
            while (_timer is not null && await _timer.WaitForNextTickAsync(_cts.Token))
            {
                if (!IsBusy)
                {
                    continue;
                }

                var wasBusy = IsBusy;
                _overview = await UpdateService.GetOverviewAsync(_cts.Token);
                if (wasBusy && !IsBusy)
                {
                    await CheckAsync();
                }

                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshAsync()
    {
        _overview = await UpdateService.GetOverviewAsync(_cts.Token);
    }

    private async Task OnSourceChanged(AppUpdateSource source)
    {
        _source = source;
        await CheckAsync();
    }

    private async Task CheckAsync()
    {
        _checking = true;
        _checkError = null;
        await InvokeAsync(StateHasChanged);
        try
        {
            _available = await UpdateService.CheckAsync(_source, _cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _available = null;
            _checkError = $"Could not check GitHub: {ex.Message}";
        }
        finally
        {
            _checking = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task RequestUpdateAsync()
    {
        _requesting = true;
        try
        {
            var user = (await (AuthenticationState ?? Task.FromResult(new AuthenticationState(new ClaimsPrincipal())))).User;
            var tag = _source == AppUpdateSource.Release ? _available?.Version.Replace("release@", "", StringComparison.Ordinal) : null;
            await UpdateService.RequestUpdateAsync(_source, tag, user.FindFirstValue(ClaimTypes.NameIdentifier), user.Identity?.Name, _cts.Token);
            Snackbar.Add("Update queued. The manager will restart within a couple of minutes.", Severity.Info);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
        finally
        {
            _requesting = false;
        }
    }

    private async Task CancelRequestAsync()
    {
        var user = (await (AuthenticationState ?? Task.FromResult(new AuthenticationState(new ClaimsPrincipal())))).User;
        await UpdateService.CancelRequestAsync(user.FindFirstValue(ClaimTypes.NameIdentifier), _cts.Token);
        Snackbar.Add("Queued update cancelled.", Severity.Info);
        await RefreshAsync();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _timer?.Dispose();
        _timer = null;
        _cts.Dispose();
    }
}
