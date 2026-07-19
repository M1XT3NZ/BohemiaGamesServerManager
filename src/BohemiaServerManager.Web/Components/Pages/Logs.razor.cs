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

public partial class Logs
{
    private List<GameServer> _servers = [];
    private List<ServerEvent> _events = [];
    private List<TaskExecutionLogEntry> _operationLogs = [];
    private Guid? _serverId;
    private string? _search;

    private IEnumerable<ServerEvent> FilteredEvents => string.IsNullOrWhiteSpace(_search)
        ? _events
        : _events.Where(x =>
            x.EventType.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.Message.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.Severity.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || (x.GameServer?.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) == true));

    private IEnumerable<TaskExecutionLogEntry> FilteredOperationLogs => string.IsNullOrWhiteSpace(_search)
        ? _operationLogs
        : _operationLogs.Where(x =>
            x.Line.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.ProgressState.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.TaskExecution?.ActionKind.ToString().Contains(_search, StringComparison.OrdinalIgnoreCase) == true);

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _servers = await DbContext.GameServers.ToListAsync();
        _servers = _servers.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var events = await DbContext.ServerEvents
            .Include(x => x.GameServer)
            .Where(x => _serverId == null || x.GameServerId == _serverId)
            .ToListAsync();
        _events = events
            .OrderByDescending(x => x.CreatedAt)
            .Take(300)
            .ToList();

        var logs = await DbContext.TaskExecutionLogEntries
            .Include(x => x.TaskExecution)
            .ToListAsync();
        _operationLogs = logs
            .Where(x => _serverId == null || x.TaskExecution?.GameServerId == _serverId)
            .OrderByDescending(x => x.Timestamp)
            .Take(500)
            .ToList();
    }

    private static string GetSeverityClass(string severity) => severity.ToLowerInvariant() switch
    {
        "error" => "bsm-status-crashed",
        "warning" => "bsm-status-transition",
        "information" => "bsm-status-updating",
        _ => "bsm-status-stopped"
    };

    private static string GetSeverityDotClass(string severity) => severity.ToLowerInvariant() switch
    {
        "error" => "error",
        "warning" => "busy",
        "information" => "busy",
        _ => "offline"
    };
}
