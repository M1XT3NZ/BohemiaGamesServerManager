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

public partial class Profiles
{
    private List<ServerProfile> _profiles = [];
    private ServerProfile? _pendingDelete;
    private Guid? _editingId;
    private string _name = "";
    private ProfileKind _kind = ProfileKind.CompleteServer;
    private string _description = "";
    private string _dataJson = "{}";
    private string? _search;

    private IEnumerable<ServerProfile> FilteredProfiles =>
        string.IsNullOrWhiteSpace(_search)
            ? _profiles
            : _profiles.Where(x =>
                x.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)
                || x.Description.Contains(_search, StringComparison.OrdinalIgnoreCase)
                || GetKindName(x.Kind).Contains(_search, StringComparison.OrdinalIgnoreCase));

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var profiles = await DbContext.ServerProfiles
            .Include(x => x.Revisions)
            .ToListAsync();
        _profiles = profiles
            .OrderBy(x => x.Kind)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task SaveAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_name))
            {
                throw new InvalidOperationException("Profile name is required.");
            }

            var profile = _editingId is null
                ? new ServerProfile()
                : await DbContext.ServerProfiles.FirstOrDefaultAsync(x => x.Id == _editingId.Value)
                    ?? throw new InvalidOperationException("Profile was not found.");

            if (_editingId is null)
            {
                DbContext.ServerProfiles.Add(profile);
            }

            profile.Name = _name.Trim();
            profile.Kind = _kind;
            profile.Description = _description.Trim();
            profile.DataJson = string.IsNullOrWhiteSpace(_dataJson) ? "{}" : _dataJson.Trim();
            await DbContext.SaveChangesAsync();
            ResetForm();
            Snackbar.Add("Profile saved.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private void Edit(ServerProfile profile)
    {
        _editingId = profile.Id;
        _name = profile.Name;
        _kind = profile.Kind;
        _description = profile.Description;
        _dataJson = profile.DataJson;
    }

    private async Task DuplicateAsync(ServerProfile profile)
    {
        var copy = new ServerProfile
        {
            Name = $"{profile.Name} Copy",
            Kind = profile.Kind,
            Description = profile.Description,
            DataJson = profile.DataJson
        };
        DbContext.ServerProfiles.Add(copy);
        await DbContext.SaveChangesAsync();
        Snackbar.Add("Profile duplicated.", Severity.Success);
        await LoadAsync();
    }

    private async Task RequestDeleteAsync(ServerProfile profile)
    {
        if (!await DialogService.ConfirmAsync(
                $"Delete profile \"{profile.Name}\"?",
                $"The profile and its {DisplayNames.Count(profile.Revisions.Count, "saved revision")} are deleted. This can't be undone.",
                "Delete Profile"))
        {
            return;
        }

        _pendingDelete = profile;
        await ConfirmDeleteAsync();
    }

    private async Task ConfirmDeleteAsync()
    {
        if (_pendingDelete is null)
        {
            return;
        }

        DbContext.ServerProfileRevisions.RemoveRange(DbContext.ServerProfileRevisions.Where(x => x.ServerProfileId == _pendingDelete.Id));
        DbContext.ServerProfiles.Remove(_pendingDelete);
        _pendingDelete = null;
        await DbContext.SaveChangesAsync();
        Snackbar.Add("Profile deleted.", Severity.Success);
        await LoadAsync();
    }

    private void ResetForm()
    {
        _editingId = null;
        _name = "";
        _kind = ProfileKind.CompleteServer;
        _description = "";
        _dataJson = "{}";
    }

    private static string GetKindName(ProfileKind kind) => kind switch
    {
        ProfileKind.CompleteServer => "Complete server",
        ProfileKind.ModPreset => "Mod preset",
        ProfileKind.LaunchParameters => "Launch parameters",
        ProfileKind.RestartPolicy => "Restart policy",
        ProfileKind.BackupPolicy => "Backup policy",
        ProfileKind.UpdatePolicy => "Update policy",
        _ => kind.ToString()
    };
}
