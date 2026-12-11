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

public partial class Home
{
    private DashboardSnapshot? _snapshot;
    private readonly CancellationTokenSource _cts = new();
    private IDisposable? _dashboardSubscription;
    private bool _refreshQueued;

    protected override async Task OnInitializedAsync()
    {
        _dashboardSubscription = RealtimeNotifier.SubscribeDashboardChanged(QueueRefresh);
        await RefreshAsync();
    }

    private void QueueRefresh()
    {
        if (_refreshQueued)
        {
            return;
        }

        _refreshQueued = true;
        _ = InvokeAsync(async () =>
        {
            try
            {
                await RefreshAsync();
                StateHasChanged();
            }
            finally
            {
                _refreshQueued = false;
            }
        });
    }

    private async Task RefreshAsync() => _snapshot = await DashboardService.GetSnapshotAsync(_cts.Token);
    private async Task StartServer(Guid id) => await RunCommand(() => Commands.StartAsync(id, null, _cts.Token), "Start requested.");
    private async Task StopServer(Guid id) => await RunCommand(() => Commands.StopAsync(id, null, _cts.Token), "Stop requested.");
    private async Task RestartServer(Guid id) => await RunCommand(() => Commands.RestartAsync(id, null, _cts.Token), "Restart requested.");
    private async Task UpdateServer(Guid id) => await RunCommand(() => Commands.UpdateAsync(id, null, CancellationToken.None), "Update requested.");

    private async Task RunCommand(Func<Task> action, string message)
    {
        try
        {
            await action();
            Snackbar.Add(message, Severity.Success);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    public ValueTask DisposeAsync()
    {
        _dashboardSubscription?.Dispose();
        _cts.Cancel();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }
}
