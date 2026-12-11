using BohemiaServerManager.Web.Components.Shared;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages;

public partial class Workshop
{
    private List<GameDefinition> _gameDefinitions = [];
    private List<ModPresetSummaryModel> _presets = [];
    private ModPresetDetailModel? _detail;
    private Guid _newPresetGameDefinitionId;
    private string _newPresetName = "";
    private string _renamePresetName = "";
    private string _importNameOverride = "";
    private string _workshopIds = "";
    private string _collectionIdOrUrl = "";
    private Guid _copySourcePresetId;
    private string _reforgerSearch = "";
    private string? _reforgerSearchError;
    private int _reforgerSearchTotalCount;
    private int _reforgerSearchPage = 1;
    private int _reforgerSearchPageSize = 24;
    private bool _reforgerSearchBusy;
    private bool _addServerSide;
    private bool _addClientSide = true;
    private bool _addHeadlessClientSide;
    private readonly HashSet<Guid> _selectedServerIds = [];
    private List<ReforgerWorkshopSearchResultModel> _reforgerSearchResults = [];

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _gameDefinitions = await DbContext.GameDefinitions
            .Where(x => x.SupportsWorkshopMods)
            .OrderBy(x => x.Name)
            .ToListAsync();
        _newPresetGameDefinitionId = _newPresetGameDefinitionId == Guid.Empty
            ? _gameDefinitions.FirstOrDefault()?.Id ?? Guid.Empty
            : _newPresetGameDefinitionId;
        _presets = (await PresetService.ListAsync(CancellationToken.None)).ToList();

        if (_detail is not null && _presets.Any(x => x.Id == _detail.Id))
        {
            await SelectPresetAsync(_detail.Id);
        }
        else if (_detail is null && _presets.Count > 0)
        {
            await SelectPresetAsync(_presets[0].Id);
        }
        else
        {
            _detail = null;
            _selectedServerIds.Clear();
        }
    }

    private async Task SelectPresetAsync(Guid presetId)
    {
        _detail = await PresetService.GetAsync(presetId, CancellationToken.None);
        _renamePresetName = _detail.Name;
        EnsureCopySourcePresetSelection();
        _selectedServerIds.Clear();
        foreach (var server in _detail.Servers.Where(x => x.IsAssigned))
        {
            _selectedServerIds.Add(server.ServerId);
        }
    }

    private async Task CreatePresetAsync()
    {
        try
        {
            var id = await PresetService.CreateAsync(_newPresetGameDefinitionId, _newPresetName, CancellationToken.None);
            _newPresetName = "";
            Snackbar.Add("Preset created.", Severity.Success);
            await LoadAsync();
            await SelectPresetAsync(id);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task RenamePresetAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            await PresetService.RenameAsync(_detail.Id, _renamePresetName, CancellationToken.None);
            Snackbar.Add("Preset renamed.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task DuplicatePresetAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var id = await PresetService.DuplicateAsync(_detail.Id, null, CancellationToken.None);
            Snackbar.Add("Preset duplicated.", Severity.Success);
            await LoadAsync();
            await SelectPresetAsync(id);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task CheckPresetUpdatesAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var changed = await PresetService.CheckForUpdatesAsync(_detail.Id, CancellationToken.None);
            Snackbar.Add($"Checked Workshop metadata; refreshed {DisplayNames.Count(changed, "mod record")}.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ExportPresetAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var json = await PresetService.ExportJsonAsync(_detail.Id, CancellationToken.None);
            var fileName = $"{MakeSafeFileName(_detail.Name)}.modpreset.json";
            await JS.InvokeVoidAsync("BlazorDownloadText", fileName, "application/json", json);
            Snackbar.Add("Preset exported.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task CopyModsFromPresetAsync()
    {
        if (_detail is null || _copySourcePresetId == Guid.Empty)
        {
            return;
        }

        try
        {
            var copied = await PresetService.CopyEntriesAsync(_detail.Id, _copySourcePresetId, CancellationToken.None);
            Snackbar.Add($"Copied {DisplayNames.Count(copied, "mod")} from source preset.", copied == 0 ? Severity.Info : Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ExportArma3LauncherPresetAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var html = await PresetService.ExportArma3LauncherHtmlAsync(_detail.Id, CancellationToken.None);
            var fileName = $"{MakeSafeFileName(_detail.Name)}.html";
            await JS.InvokeVoidAsync("BlazorDownloadText", fileName, "text/html", html);
            Snackbar.Add("Arma 3 Launcher preset exported.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ImportPresetFileAsync(IBrowserFile? file)
    {
        if (file is null)
        {
            return;
        }

        try
        {
            await using var stream = file.OpenReadStream(2 * 1024 * 1024);
            using var reader = new StreamReader(stream);
            var content = await reader.ReadToEndAsync();
            var result = await PresetService.ImportAsync(file.Name, content, _importNameOverride, CancellationToken.None);
            _importNameOverride = "";
            Snackbar.Add($"Imported \"{result.PresetName}\" with {DisplayNames.Count(result.ImportedMods, "mod")}.", Severity.Success);
            await LoadAsync();
            await SelectPresetAsync(result.PresetId);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task RequestDeletePresetAsync()
    {
        if (_detail is null
            || !await DialogService.ConfirmAsync(
                $"Delete preset \"{_detail.Name}\"?",
                "Servers using this preset lose their mod assignment. Downloaded Workshop folders stay on disk.",
                "Delete Preset"))
        {
            return;
        }

        await DeletePresetAsync();
    }

    private async Task DeletePresetAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            await PresetService.DeleteAsync(_detail.Id, CancellationToken.None);
            _detail = null;
            Snackbar.Add("Preset deleted.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task AddModsAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var added = await PresetService.AddManyAsync(_detail.Id, _workshopIds, _addServerSide, _addClientSide, CancellationToken.None, _addHeadlessClientSide);
            _workshopIds = "";
            Snackbar.Add($"Added {DisplayNames.Count(added, "mod")}.", added == 0 ? Severity.Info : Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private int? PresetWorkshopAppId =>
        _detail is null ? null : _gameDefinitions.FirstOrDefault(x => x.Id == _detail.GameDefinitionId)?.SteamWorkshopAppId;

    private async Task AddSteamWorkshopResultAsync(SteamWorkshopSearchResultModel result)
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var added = await PresetService.AddManyAsync(_detail.Id, result.WorkshopId, _addServerSide, _addClientSide, CancellationToken.None, _addHeadlessClientSide);
            Snackbar.Add(added == 0 ? $"{result.Title} is already in this preset." : $"Added {result.Title}.", added == 0 ? Severity.Info : Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private bool HasNextReforgerSearchPage => _reforgerSearchPage * _reforgerSearchPageSize < _reforgerSearchTotalCount;

    private Task BrowseReforgerWorkshopAsync()
    {
        _reforgerSearch = "";
        return SearchReforgerWorkshopAsync(resetPage: true);
    }

    private Task LoadReforgerWorkshopPageAsync(int page)
    {
        _reforgerSearchPage = Math.Max(1, page);
        return SearchReforgerWorkshopAsync(resetPage: false);
    }

    private async Task SearchReforgerWorkshopAsync(bool resetPage)
    {
        _reforgerSearchError = null;
        _reforgerSearchResults.Clear();
        _reforgerSearchTotalCount = 0;
        if (resetPage)
        {
            _reforgerSearchPage = 1;
        }

        try
        {
            _reforgerSearchBusy = true;
            var results = await ReforgerWorkshopResolver.SearchAsync(_reforgerSearch, _reforgerSearchPage, CancellationToken.None);
            _reforgerSearchResults = results.Results.ToList();
            _reforgerSearchTotalCount = results.TotalCount;
            _reforgerSearchPage = results.Page;
            if (_reforgerSearchResults.Count > 0)
            {
                _reforgerSearchPageSize = Math.Max(_reforgerSearchPageSize, _reforgerSearchResults.Count);
            }
            if (_reforgerSearchResults.Count == 0)
            {
                _reforgerSearchError = string.IsNullOrWhiteSpace(_reforgerSearch)
                    ? "The Reforger Workshop browser returned no add-ons."
                    : "No Reforger add-ons matched that search.";
            }
        }
        catch (Exception ex)
        {
            _reforgerSearchError = ex.Message;
        }
        finally
        {
            _reforgerSearchBusy = false;
        }
    }

    private async Task AddReforgerWorkshopResultAsync(ReforgerWorkshopSearchResultModel result)
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var added = await PresetService.AddManyAsync(
                _detail.Id,
                result.AddonId,
                isServerSide: false,
                isClientSide: true,
                CancellationToken.None);
            Snackbar.Add($"Added {DisplayNames.Count(added, "Reforger add-on")}, including dependencies.", added == 0 ? Severity.Info : Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task HandleReforgerSearchKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await SearchReforgerWorkshopAsync(resetPage: true);
        }
    }

    private async Task ImportCollectionAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            var added = await PresetService.ImportCollectionAsync(_detail.Id, _collectionIdOrUrl, _addServerSide, _addClientSide, CancellationToken.None, _addHeadlessClientSide);
            _collectionIdOrUrl = "";
            Snackbar.Add($"Imported {DisplayNames.Count(added, "collection item")}.", added == 0 ? Severity.Info : Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ToggleModAsync(Guid entryId, bool enabled)
    {
        await PresetService.ToggleAsync(entryId, enabled, CancellationToken.None);
        await LoadAsync();
    }

    private Task RemoveModAsync(Guid entryId)
    {
        var entry = _detail?.Entries.FirstOrDefault(x => x.EntryId == entryId);
        if (_detail is null || entry is null)
        {
            return Task.CompletedTask;
        }

        // Hide now, delete when the undo window closes.
        _detail = _detail with { Entries = _detail.Entries.Where(x => x.EntryId != entryId).ToList() };
        Snackbar.AddUndo(
            $"Removed {entry.Title}.",
            undo: () => InvokeAsync(async () =>
            {
                await LoadAsync();
                StateHasChanged();
            }),
            commit: () => InvokeAsync(async () =>
            {
                try
                {
                    await PresetService.RemoveEntryAsync(entryId, CancellationToken.None);
                    await LoadAsync();
                    StateHasChanged();
                }
                catch (Exception ex)
                {
                    Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
                }
            }));
        return Task.CompletedTask;
    }

    private async Task AssignPresetAsync()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            await PresetService.AssignAsync(_detail.Id, _selectedServerIds.ToArray(), CancellationToken.None);
            Snackbar.Add($"Assigned preset to {DisplayNames.Count(_selectedServerIds.Count, "server")}.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private bool IsServerSelected(Guid serverId) => _selectedServerIds.Contains(serverId);

    private bool IsWorkshopEntryInPreset(string workshopId) =>
        _detail?.Entries.Any(x => string.Equals(x.WorkshopId, workshopId, StringComparison.OrdinalIgnoreCase)) == true;

    private List<ModPresetSummaryModel> CompatibleCopySourcePresets =>
        _detail is null
            ? []
            : _presets
                .Where(x => x.Id != _detail.Id && x.GameDefinitionId == _detail.GameDefinitionId)
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

    private void EnsureCopySourcePresetSelection()
    {
        var compatible = CompatibleCopySourcePresets;
        if (compatible.Count == 0)
        {
            _copySourcePresetId = Guid.Empty;
            return;
        }

        if (!compatible.Any(x => x.Id == _copySourcePresetId))
        {
            _copySourcePresetId = compatible[0].Id;
        }
    }

    private string GetPresetRowClass(ModPresetSummaryModel preset, int rowNumber) =>
        _detail?.Id == preset.Id ? "bsm-selected-row" : string.Empty;

    private void ToggleServerSelection(Guid serverId, bool selected)
    {
        if (selected)
        {
            _selectedServerIds.Add(serverId);
        }
        else
        {
            _selectedServerIds.Remove(serverId);
        }
    }

    private int ModCount(WorkshopModUpdateState? state = null) =>
        state is null
            ? _detail?.Entries.Count ?? 0
            : _detail?.Entries.Count(x => x.UpdateState == state.Value) ?? 0;

    private bool IsArma3Preset =>
        _detail is not null && _gameDefinitions.Any(x => x.Id == _detail.GameDefinitionId && x.Kind == GameKind.Arma3);

    private bool IsReforgerPreset =>
        _detail is not null && _gameDefinitions.Any(x => x.Id == _detail.GameDefinitionId && x.UsesReforgerAddons);

    private static string GetPresetGameLabel(GameDefinition game) =>
        game.Kind is GameKind.DayZ or GameKind.DayZExperimental && game.SteamWorkshopAppId is not null
            ? $"{game.Name} ({game.Branch}, Workshop app {game.SteamWorkshopAppId})"
            : game.Name;

    private static string MakeSafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(value.Select(x => invalid.Contains(x) ? '-' : x).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "mod-preset" : clean;
    }
}
