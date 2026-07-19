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
    private string _actionFilter = "";
    private string _resultFilter = "";
    private string _userFilter = "";
    private AuditLogEntry? _selectedEntry;

    private IReadOnlyList<AuditLogEntry> FilteredEntries => _entries
        .Where(MatchesSearch)
        .Where(MatchesFilters)
        .ToArray();

    private IReadOnlyList<string> ActionOptions => _entries
        .Select(x => x.Action)
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private IReadOnlyList<string> ResultOptions => _entries
        .Select(x => x.Result)
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private IReadOnlyList<string> UserOptions => _entries
        .Select(x => string.IsNullOrWhiteSpace(x.UserName) ? "(system)" : x.UserName)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
        .ToArray();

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
        if (_selectedEntry is not null && _entries.All(x => x.Id != _selectedEntry.Id))
        {
            _selectedEntry = null;
        }
    }

    private static bool IsFailure(string result) => result.Contains("fail", StringComparison.OrdinalIgnoreCase);

    private bool MatchesSearch(AuditLogEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_search))
        {
            return true;
        }

        return Contains(entry.UserName, _search)
            || Contains(entry.UserId, _search)
            || Contains(entry.Action, _search)
            || Contains(entry.Target, _search)
            || Contains(entry.Result, _search)
            || Contains(entry.IpAddress, _search)
            || Contains(entry.PreviousValueJson, _search)
            || Contains(entry.NewValueJson, _search);
    }

    private bool MatchesFilters(AuditLogEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(_actionFilter)
            && !string.Equals(entry.Action, _actionFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_resultFilter)
            && !string.Equals(entry.Result, _resultFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_userFilter)
            && !string.Equals(DisplayUser(entry), _userFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private void SelectEntry(AuditLogEntry entry) => _selectedEntry = entry;

    private void ClearSelectedEntry() => _selectedEntry = null;

    private void ClearFilters()
    {
        _search = null;
        _actionFilter = "";
        _resultFilter = "";
        _userFilter = "";
    }

    private static bool Contains(string? value, string search) =>
        value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;

    private static string DisplayUser(AuditLogEntry entry) =>
        string.IsNullOrWhiteSpace(entry.UserName) ? "(system)" : entry.UserName;

    private static string DisplayValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string FormatJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Not recorded.";
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            return JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return value;
        }
    }
}
