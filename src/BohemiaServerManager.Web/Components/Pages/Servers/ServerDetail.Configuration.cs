using BohemiaServerManager.Web.Components.Shared;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private async Task LoadConfigurationAsync()
    {
        if (_server is null)
        {
            return;
        }

        _configurationError = null;
        _configurationPath = ConfigurationPath;
        try
        {
            _configurationText = await ConfigurationService.ReadAsync(Id, CancellationToken.None);
            var form = await ConfigurationService.ReadGameFormAsync(Id, CancellationToken.None);
            if (form.Arma3 is not null)
            {
                _arma3Configuration = Arma3ConfigurationEditModel.From(form.Arma3);
            }
            if (form.DayZ is not null)
            {
                _dayZConfiguration = DayZConfigurationEditModel.From(form.DayZ);
            }
            if (form.Reforger is not null)
            {
                _reforgerConfiguration = ReforgerConfigurationEditModel.From(form.Reforger);
                _reforgerScenarioPresets = (await ConfigurationService.GetReforgerScenarioPresetsAsync(Id, CancellationToken.None)).ToList();
            }
            _configurationRevisions = (await ConfigurationService.GetRevisionsAsync(Id, CancellationToken.None)).ToList();
            await SyncConfigurationEditorAsync();
        }
        catch (Exception ex)
        {
            _configurationError = ex.Message;
        }
    }

    private async Task SaveGameConfigurationFormAsync()
    {
        try
        {
            var model = IsReforger
                ? new GameConfigurationFormModel(GameKind.ArmaReforger, null, null, _reforgerConfiguration.ToModel())
                : IsDayZ
                    ? new GameConfigurationFormModel(_server!.GameDefinition!.Kind, null, _dayZConfiguration.ToModel(), null)
                    : new GameConfigurationFormModel(GameKind.Arma3, _arma3Configuration.ToModel(), null, null);
            var result = await ConfigurationService.SaveGameFormAsync(Id, model, null, CancellationToken.None);
            if (!result.IsValid)
            {
                _configurationError = string.Join(" ", result.Errors);
                _configurationStatus = null;
                Snackbar.Add("Configuration validation failed.", Severity.Error, options => options.RequireInteraction = true);
                return;
            }

            Snackbar.Add("Configuration form saved.", Severity.Success);
            _configurationError = null;
            var status = $"Configuration form saved to {_configurationPath}.";
            await LoadConfigurationAsync();
            _configurationStatus = status;
            await LoadReadinessAsync();
        }
        catch (Exception ex)
        {
            _configurationError = ex.Message;
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task RequestRawConfigurationSaveAsync()
    {
        if (await DialogService.ConfirmAsync(
                "Save the raw configuration?",
                "The file is overwritten with the Raw editor's text (a revision is kept). The Form tab reloads from the file, so unsaved form edits are discarded.",
                "Save Raw"))
        {
            await SaveConfigurationAsync();
        }
    }

    private async Task RequestConfigurationResetAsync()
    {
        if (await DialogService.ConfirmAsync(
                "Reset configuration to the default template?",
                "Every setting in this configuration file is replaced by the game's default template. The current file is kept as a revision you can restore.",
                "Reset Configuration"))
        {
            await ResetConfigurationAsync();
        }
    }

    private async Task SaveConfigurationAsync()
    {
        if (_server is null)
        {
            return;
        }

        try
        {
            await ReadConfigurationEditorTextAsync();
            var result = await ConfigurationService.SaveAsync(Id, _configurationText, null, CancellationToken.None);
            if (!result.IsValid)
            {
                _configurationError = string.Join(" ", result.Errors);
                _configurationStatus = null;
                Snackbar.Add("Configuration validation failed.", Severity.Error, options => options.RequireInteraction = true);
                return;
            }

            Snackbar.Add("Raw configuration saved.", Severity.Success);
            _configurationError = null;
            var status = $"Raw configuration saved to {_configurationPath}.";
            await LoadConfigurationAsync();
            _configurationStatus = status;
            await LoadReadinessAsync();
        }
        catch (Exception ex)
        {
            _configurationError = ex.Message;
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ResetConfigurationAsync()
    {
        try
        {
            _configurationText = await ConfigurationService.ResetToDefaultAsync(Id, null, CancellationToken.None);
            Snackbar.Add("Configuration reset.", Severity.Success);
            _configurationError = null;
            var status = $"Configuration reset at {_configurationPath}.";
            await LoadConfigurationAsync();
            _configurationStatus = status;
            await LoadReadinessAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task RestoreConfigurationRevisionAsync(Guid revisionId)
    {
        try
        {
            _configurationText = await ConfigurationService.RestoreRevisionAsync(Id, revisionId, null, CancellationToken.None);
            Snackbar.Add("Configuration revision restored.", Severity.Success);
            _configurationError = null;
            var status = $"Configuration revision restored to {_configurationPath}.";
            await LoadConfigurationAsync();
            _configurationStatus = status;
            await LoadReadinessAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private void AddArma3Mission() =>
        _arma3Configuration.Missions.Add(new Arma3MissionEditModel
        {
            ClassName = $"Mission{_arma3Configuration.Missions.Count + 1}",
            Difficulty = "Regular"
        });

    private void RemoveArma3Mission(Arma3MissionEditModel mission)
    {
        var missions = _arma3Configuration.Missions;
        var index = missions.IndexOf(mission);
        if (index < 0)
        {
            return;
        }

        missions.RemoveAt(index);
        Snackbar.AddUndo(
            $"Removed mission {mission.ClassName}. Save the form to apply.",
            undo: () => InvokeAsync(() =>
            {
                missions.Insert(Math.Min(index, missions.Count), mission);
                StateHasChanged();
            }),
            commit: () => Task.CompletedTask);
    }

    private void MoveArma3Mission(Arma3MissionEditModel mission, int offset)
    {
        var index = _arma3Configuration.Missions.IndexOf(mission);
        var newIndex = index + offset;
        if (index < 0 || newIndex < 0 || newIndex >= _arma3Configuration.Missions.Count)
        {
            return;
        }

        _arma3Configuration.Missions.RemoveAt(index);
        _arma3Configuration.Missions.Insert(newIndex, mission);
    }

    private static void AddArma3MissionParameter(Arma3MissionEditModel mission) =>
        mission.Parameters.Add(new MissionParameterEditModel());

    private void RemoveArma3MissionParameter(Arma3MissionEditModel mission, MissionParameterEditModel parameter)
    {
        var parameters = mission.Parameters;
        var index = parameters.IndexOf(parameter);
        if (index < 0)
        {
            return;
        }

        parameters.RemoveAt(index);
        Snackbar.AddUndo(
            $"Removed parameter {parameter.Name}. Save the form to apply.",
            undo: () => InvokeAsync(() =>
            {
                parameters.Insert(Math.Min(index, parameters.Count), parameter);
                StateHasChanged();
            }),
            commit: () => Task.CompletedTask);
    }

    private static Task SetArma3MissionPresetAsync(Arma3MissionEditModel mission, string preset)
    {
        mission.MissionPreset = string.IsNullOrWhiteSpace(preset) ? "Generic" : preset;
        mission.ApplyPresetDefaults();
        return Task.CompletedTask;
    }

    private static Task SetAntistasiMapTemplateAsync(Arma3MissionEditModel mission, string template)
    {
        mission.AntistasiMapTemplate = template;
        if (!string.IsNullOrWhiteSpace(template))
        {
            mission.Template = template;
        }

        return Task.CompletedTask;
    }
}
