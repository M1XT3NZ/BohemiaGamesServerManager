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

public partial class Backups
{
    private List<GameServer> _servers = [];
    private List<BackupDefinition> _definitions = [];
    private List<BackupRecord> _records = [];
    private BackupDefinition? _pendingDelete;
    private Guid? _editingId;
    private Guid _serverId;
    private string _name = "";
    private string _includedPathsJson = "[]";
    private int _retentionDays = 14;
    private long _maximumBytes;
    private bool _compress = true;

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _servers = await DbContext.GameServers.Include(x => x.GameDefinition).ToListAsync();
        _servers = _servers.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (_serverId == Guid.Empty)
        {
            _serverId = _servers.FirstOrDefault()?.Id ?? Guid.Empty;
        }

        _definitions = await DbContext.BackupDefinitions.Include(x => x.GameServer).ToListAsync();
        _definitions = _definitions.OrderBy(x => x.GameServer?.Name).ThenBy(x => x.Name).ToList();
        _records = await DbContext.BackupRecords.Include(x => x.BackupDefinition).ToListAsync();
        _records = _records.OrderByDescending(x => x.CompletedAt ?? x.CreatedAt).ToList();
    }

    private async Task SaveAsync()
    {
        try
        {
            if (_serverId == Guid.Empty)
            {
                throw new InvalidOperationException("Select a server.");
            }

            if (string.IsNullOrWhiteSpace(_name))
            {
                throw new InvalidOperationException("Policy name is required.");
            }

            var definition = _editingId is null
                ? new BackupDefinition()
                : await DbContext.BackupDefinitions.FirstOrDefaultAsync(x => x.Id == _editingId.Value)
                    ?? throw new InvalidOperationException("Backup policy was not found.");
            if (_editingId is null)
            {
                DbContext.BackupDefinitions.Add(definition);
            }

            definition.GameServerId = _serverId;
            definition.Name = _name.Trim();
            definition.IncludedPathsJson = string.IsNullOrWhiteSpace(_includedPathsJson) ? "[]" : _includedPathsJson.Trim();
            definition.RetentionDays = _retentionDays;
            definition.MaximumBytes = _maximumBytes;
            definition.Compress = _compress;
            await DbContext.SaveChangesAsync();
            ResetForm();
            Snackbar.Add("Backup policy saved.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private void Edit(BackupDefinition definition)
    {
        _editingId = definition.Id;
        _serverId = definition.GameServerId;
        _name = definition.Name;
        _includedPathsJson = definition.IncludedPathsJson;
        _retentionDays = definition.RetentionDays;
        _maximumBytes = definition.MaximumBytes;
        _compress = definition.Compress;
    }

    private async Task RequestDeleteAsync(BackupDefinition definition)
    {
        if (!await DialogService.ConfirmAsync(
                $"Delete backup policy \"{definition.Name}\"?",
                "The policy and its backup records are deleted. Archive files already on disk are kept.",
                "Delete Policy"))
        {
            return;
        }

        _pendingDelete = definition;
        await ConfirmDeleteAsync();
    }

    private async Task ConfirmDeleteAsync()
    {
        if (_pendingDelete is null)
        {
            return;
        }

        DbContext.BackupRecords.RemoveRange(DbContext.BackupRecords.Where(x => x.BackupDefinitionId == _pendingDelete.Id));
        DbContext.BackupDefinitions.Remove(_pendingDelete);
        _pendingDelete = null;
        await DbContext.SaveChangesAsync();
        Snackbar.Add("Backup policy deleted.", Severity.Success);
        await LoadAsync();
    }

    private void ResetForm()
    {
        _editingId = null;
        _serverId = _servers.FirstOrDefault()?.Id ?? Guid.Empty;
        _name = "";
        _includedPathsJson = "[]";
        _retentionDays = 14;
        _maximumBytes = 0;
        _compress = true;
    }
}
