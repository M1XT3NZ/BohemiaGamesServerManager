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

public partial class Audit
{
    private List<AuditLogEntry> _entries = [];
    private string? _search;

    private IEnumerable<AuditLogEntry> FilteredEntries => string.IsNullOrWhiteSpace(_search)
        ? _entries
        : _entries.Where(x =>
            x.UserName.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.Action.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.Target.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.Result.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || x.IpAddress.Contains(_search, StringComparison.OrdinalIgnoreCase));

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var entries = await DbContext.AuditLogEntries.ToListAsync();
        _entries = entries
            .OrderByDescending(x => x.Timestamp)
            .Take(500)
            .ToList();
    }

    private static bool IsFailure(string result) => result.Contains("fail", StringComparison.OrdinalIgnoreCase);
}
