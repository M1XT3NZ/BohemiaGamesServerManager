using BohemiaServerManager.Core.Enums;
using Microsoft.EntityFrameworkCore;
using MudBlazor;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    private async Task LoadAsync()
    {
        _server = await DbContext.GameServers
            .AsSplitQuery()
            .Include(x => x.GameDefinition)
            .Include(x => x.LaunchParameters)
            .Include(x => x.Metrics)
            .Include(x => x.ModAssignments)
                .ThenInclude(x => x.ModPreset)
                    .ThenInclude(x => x!.Entries)
                        .ThenInclude(x => x.WorkshopMod)
            .FirstOrDefaultAsync(x => x.Id == Id);
        if (_server is null)
        {
            return;
        }

        _breadcrumbs = [new("Servers", "servers"), new(_server.Name, null, disabled: true)];
        _latestMetric = _server.Metrics.OrderByDescending(x => x.ObservedAt).FirstOrDefault();
        await LoadMetricHistoryAsync();
        var provider = Providers.GetProvider(_server.GameDefinition!.Kind);
        _launchPreview = provider.BuildCommandPreview(_server, _server.LaunchParameters.OrderBy(x => x.SortOrder).ToArray(), OperatingSystem.IsWindows());
        _globalSteamCmdDirectory = await AppSettings.GetSteamCmdDirectoryAsync(CancellationToken.None);
        await LoadHistoryAsync();
        await LoadConfigurationAsync();
        await LoadReadinessAsync();
        await LoadSteamCredentialStatusAsync();
        await LoadModsAsync();
        await LoadLogFilesAsync();
        LoadSettingsModel();
    }

    private async Task LoadSteamCredentialStatusAsync()
    {
        var credentials = await SteamCredentialStore.GetAsync(CancellationToken.None);
        _steamLoginDisplay = string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase)
            ? "anonymous"
            : $"{credentials.LoginName} ({(string.IsNullOrWhiteSpace(credentials.Password) ? "password not stored" : "password stored")})";
    }

    private async Task LoadReadinessAsync()
    {
        try
        {
            _readiness = (await ReadinessService.GetAsync(Id, CancellationToken.None)).ToList();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task LoadHistoryAsync()
    {
        var taskRows = await DbContext.TaskExecutions
            .Include(x => x.Stages)
            .Where(x => x.GameServerId == Id)
            .ToListAsync();
        _taskExecutions = taskRows
            .OrderByDescending(x => x.FinishedAt ?? x.StartedAt)
            .Take(10)
            .ToList();
        _latestUpdate = _taskExecutions.FirstOrDefault(x => x.ActionKind == ScheduledActionKind.UpdateServer);
        _latestOperation = _taskExecutions.FirstOrDefault(x => x.ActionKind is ScheduledActionKind.UpdateServer or ScheduledActionKind.UpdateMods);

        var eventRows = await DbContext.ServerEvents.Where(x => x.GameServerId == Id).ToListAsync();
        _events = eventRows
            .OrderByDescending(x => x.CreatedAt)
            .Take(10)
            .ToList();
    }
}
