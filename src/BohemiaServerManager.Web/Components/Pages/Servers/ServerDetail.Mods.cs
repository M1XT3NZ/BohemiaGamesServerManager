using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Web.Components.Shared;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private async Task LoadModsAsync()
    {
        try
        {
            _modPreset = await ModService.GetAsync(Id, CancellationToken.None);
            var currentEntryIds = _modPreset.Entries.Select(x => x.EntryId).ToHashSet();
            _selectedModEntryIds.RemoveWhere(x => !currentEntryIds.Contains(x));
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task AddModAsync()
    {
        try
        {
            await ModService.AddAsync(Id, _newWorkshopId, _newModTitle, _newModLocalPath, _newModServerSide, _newModClientSide, CancellationToken.None, _newModHeadlessClientSide);
            _newWorkshopId = "";
            _newModTitle = "";
            _newModLocalPath = "";
            _newModServerSide = false;
            _newModClientSide = true;
            Snackbar.Add("Mod added.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private bool IsServerModInstalled(string workshopId) =>
        _modPreset?.Entries.Any(x => string.Equals(x.WorkshopId, workshopId, StringComparison.OrdinalIgnoreCase)) == true;

    private async Task AddSteamWorkshopModAsync(SteamWorkshopSearchResultModel result)
    {
        try
        {
            await ModService.AddAsync(Id, result.WorkshopId, result.Title, "", _newModServerSide, _newModClientSide, CancellationToken.None, _newModHeadlessClientSide);
            Snackbar.Add($"Added {result.Title}.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task AddManyModsAsync()
    {
        try
        {
            var added = await ModService.AddManyAsync(Id, _bulkWorkshopIds, _newModServerSide, _newModClientSide, CancellationToken.None, _newModHeadlessClientSide);
            _bulkWorkshopIds = "";
            Snackbar.Add($"Added {DisplayNames.Count(added, "mod")}.", added == 0 ? Severity.Info : Severity.Success);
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
        try
        {
            await ModService.AddAsync(
                Id,
                result.AddonId,
                result.Name,
                localPath: null,
                isServerSide: false,
                isClientSide: true,
                CancellationToken.None);
            Snackbar.Add("Reforger add-on added, including dependencies.", Severity.Success);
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

    private async Task PreviewCollectionAsync()
    {
        try
        {
            _collectionPreview = await ModService.PreviewCollectionAsync(Id, _collectionIdOrUrl, CancellationToken.None);
            Snackbar.Add($"Resolved {DisplayNames.Count(_collectionPreview.TotalItems, "collection item")}.", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task CleanupLogsAsync()
    {
        var confirmed = await DialogService.ShowMessageBoxAsync(
            "Delete old log files?",
            "Log files older than the retention limits in Settings are deleted from disk. This can't be undone.",
            yesText: "Delete Old Logs",
            cancelText: "Cancel");
        if (confirmed != true)
        {
            return;
        }

        try
        {
            var settings = await AppSettings.GetLogRetentionSettingsAsync(CancellationToken.None);
            var result = await LogService.CleanupAsync(Id, settings, CancellationToken.None);
            Snackbar.Add($"Deleted {DisplayNames.Count(result.DeletedFiles, "log file")}, {DisplayFormatters.FormatWholeMegabytes(result.DeletedBytes)}.", result.DeletedFiles == 0 ? Severity.Info : Severity.Success);
            await LoadLogFilesAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ImportCollectionAsync(bool updateAfterImport)
    {
        try
        {
            var added = await ModService.ImportCollectionAsync(Id, _collectionIdOrUrl, _newModServerSide, _newModClientSide, CancellationToken.None, _newModHeadlessClientSide);
            Snackbar.Add($"Imported {DisplayNames.Count(added, "mod")} from collection.", added == 0 ? Severity.Info : Severity.Success);
            if (updateAfterImport && added > 0)
            {
                await ModService.StartUpdateEnabledModsAsync(Id, null, CancellationToken.None);
                Snackbar.Add("Enabled mod update started.", Severity.Info);
            }

            _collectionIdOrUrl = "";
            _collectionPreview = null;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ToggleModAsync(Guid entryId, bool enabled)
    {
        await ModService.ToggleAsync(entryId, enabled, CancellationToken.None);
        await LoadAsync();
    }

    private Task RemoveModAsync(Guid entryId)
    {
        var entry = _modPreset?.Entries.FirstOrDefault(x => x.EntryId == entryId);
        if (_modPreset is null || entry is null)
        {
            return Task.CompletedTask;
        }

        // Hide now, delete when the undo window closes.
        _modPreset = _modPreset with { Entries = _modPreset.Entries.Where(x => x.EntryId != entryId).ToList() };
        _selectedModEntryIds.Remove(entryId);
        Snackbar.AddUndo(
            $"Removed {entry.Title}.",
            undo: () => InvokeAsync(async () =>
            {
                await LoadModsAsync();
                StateHasChanged();
            }),
            commit: () => InvokeAsync(async () =>
            {
                try
                {
                    await ModService.RemoveAsync(entryId, CancellationToken.None);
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

    private async Task UpdateModAsync(Guid entryId)
    {
        try
        {
            await ModService.StartUpdateModAsync(Id, entryId, null, CancellationToken.None);
            Snackbar.Add("Mod update started.", Severity.Info);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task UpdateSelectedModsAsync()
    {
        if (_selectedModEntryIds.Count == 0)
        {
            Snackbar.Add("Select at least one mod first.", Severity.Warning);
            return;
        }

        try
        {
            var selectedIds = _selectedModEntryIds.ToArray();
            await ModService.StartUpdateModsAsync(Id, selectedIds, null, CancellationToken.None);
            Snackbar.Add($"Selected mod update started for {DisplayNames.Count(selectedIds.Length, "mod")}.", Severity.Info);
            _selectedModEntryIds.Clear();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task UpdateEnabledModsAsync()
    {
        try
        {
            await ModService.StartUpdateEnabledModsAsync(Id, null, CancellationToken.None);
            Snackbar.Add("Enabled mod update started.", Severity.Info);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task CheckModUpdatesAsync()
    {
        try
        {
            var changed = await ModService.CheckForUpdatesAsync(Id, CancellationToken.None);
            Snackbar.Add($"Checked Workshop metadata; refreshed {DisplayNames.Count(changed, "mod record")}.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task RetryFailedModsAsync()
    {
        try
        {
            await ModService.StartUpdateFailedModsAsync(Id, null, CancellationToken.None);
            Snackbar.Add("Failed mod retry started.", Severity.Info);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task SyncModKeysAsync()
    {
        try
        {
            var count = await ModService.SyncKeysAsync(Id, CancellationToken.None);
            Snackbar.Add($"Synchronized {DisplayNames.Count(count, "key file")}.", Severity.Success);
            await LoadReadinessAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private int ModCount(WorkshopModUpdateState? state = null) =>
        state is null
            ? _modPreset?.Entries.Count ?? 0
            : _modPreset?.Entries.Count(x => x.UpdateState == state.Value) ?? 0;

    private bool IsModSelected(Guid entryId) => _selectedModEntryIds.Contains(entryId);

    private void ToggleModSelection(Guid entryId, bool selected)
    {
        if (selected)
        {
            _selectedModEntryIds.Add(entryId);
        }
        else
        {
            _selectedModEntryIds.Remove(entryId);
        }
    }

    private void SetAllModsSelected(bool selected)
    {
        _selectedModEntryIds.Clear();
        if (selected && _modPreset is not null)
        {
            foreach (var entry in _modPreset.Entries)
            {
                _selectedModEntryIds.Add(entry.EntryId);
            }
        }
    }

    private bool AreAllModsSelected =>
        _modPreset?.Entries.Count > 0
        && _modPreset.Entries.All(x => _selectedModEntryIds.Contains(x.EntryId));
}
