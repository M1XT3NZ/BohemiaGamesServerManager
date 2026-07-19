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
                Snackbar.Add("Configuration validation failed.", Severity.Error);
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
            Snackbar.Add(ex.Message, Severity.Error);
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
            _confirmRawConfigurationSave = false;
            await ReadConfigurationEditorTextAsync();
            var result = await ConfigurationService.SaveAsync(Id, _configurationText, null, CancellationToken.None);
            if (!result.IsValid)
            {
                _configurationError = string.Join(" ", result.Errors);
                _configurationStatus = null;
                Snackbar.Add("Configuration validation failed.", Severity.Error);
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
            Snackbar.Add(ex.Message, Severity.Error);
        }
    }

    private async Task ResetConfigurationAsync()
    {
        try
        {
            _configurationText = await ConfigurationService.ResetToDefaultAsync(Id, null, CancellationToken.None);
            _confirmConfigReset = false;
            Snackbar.Add("Configuration reset.", Severity.Success);
            _configurationError = null;
            var status = $"Configuration reset at {_configurationPath}.";
            await LoadConfigurationAsync();
            _configurationStatus = status;
            await LoadReadinessAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error);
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
            Snackbar.Add(ex.Message, Severity.Error);
        }
    }

    private void AddArma3Mission() =>
        _arma3Configuration.Missions.Add(new Arma3MissionEditModel
        {
            ClassName = $"Mission{_arma3Configuration.Missions.Count + 1}",
            Difficulty = "Regular"
        });

    private void RemoveArma3Mission(Arma3MissionEditModel mission) =>
        _arma3Configuration.Missions.Remove(mission);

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

    private static void RemoveArma3MissionParameter(Arma3MissionEditModel mission, MissionParameterEditModel parameter) =>
        mission.Parameters.Remove(parameter);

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
