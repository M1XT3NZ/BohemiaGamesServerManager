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

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class Servers
{
    private List<GameServer> _servers = [];
    private GameServer? _pendingDelete;
    private string? _search;

    private IEnumerable<GameServer> FilteredServers =>
        string.IsNullOrWhiteSpace(_search)
            ? _servers
            : _servers.Where(x =>
                x.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)
                || (x.GameDefinition?.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) ?? false));

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _servers = await DbContext.GameServers.Include(x => x.GameDefinition).OrderBy(x => x.Name).ToListAsync();
    }

    private async Task RequestDeleteAsync(GameServer server)
    {
        if (!await DialogService.ConfirmAsync(
                $"Delete server \"{server.Name}\"?",
                "The server record and the files it owns (installation, profile, configuration) are deleted from disk. This can't be undone.",
                "Delete Server"))
        {
            return;
        }

        _pendingDelete = server;
        await ConfirmDeleteAsync();
    }

    private async Task ConfirmDeleteAsync()
    {
        if (_pendingDelete is null)
        {
            return;
        }

        try
        {
            await Commands.DeleteAsync(_pendingDelete.Id, null, CancellationToken.None);
            Snackbar.Add("Server and owned files deleted.", Severity.Success);
            _pendingDelete = null;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

}
