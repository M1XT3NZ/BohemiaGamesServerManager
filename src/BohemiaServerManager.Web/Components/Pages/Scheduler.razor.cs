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

public partial class Scheduler
{
    private readonly ScheduledActionKind[] _allowedActions =
    [
        ScheduledActionKind.Start,
        ScheduledActionKind.Stop,
        ScheduledActionKind.Restart,
        ScheduledActionKind.UpdateServer,
        ScheduledActionKind.UpdateMods,
        ScheduledActionKind.ValidateFiles,
        ScheduledActionKind.CreateBackup,
        ScheduledActionKind.DeleteOldBackups
    ];
    private List<ScheduledTask> _tasks = [];
    private List<GameServer> _servers = [];
    private ScheduledTaskEditModel _model = new();
    private readonly DayOfWeek[] _days =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];
    private ScheduleTemplate _scheduleTemplate = ScheduleTemplate.Daily;
    private int _hour = 4;
    private int _minute;
    private int _intervalHours = 6;
    private DayOfWeek _weeklyDay = DayOfWeek.Monday;

    private string SchedulePreview => _scheduleTemplate == ScheduleTemplate.CustomCron
        ? $"Advanced schedule: {BuildCronExpression()}"
        : $"{BuildScheduleDescription(BuildCronExpression())}. Technical value: {BuildCronExpression()}";

    protected override async Task OnInitializedAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _tasks = (await SchedulerService.ListAsync(CancellationToken.None)).ToList();
        _servers = await DbContext.GameServers.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
    }

    private async Task CreateAsync()
    {
        try
        {
            _model.CronExpression = BuildCronExpression();
            if (string.IsNullOrWhiteSpace(_model.TimeZoneId))
            {
                _model.TimeZoneId = TimeZoneInfo.Local.Id;
            }

            if (string.IsNullOrWhiteSpace(_model.Name))
            {
                _model.Name = $"{FormatAction(_model.ActionKind)} - {BuildScheduleDescription(_model.CronExpression)}";
            }

            await SchedulerService.CreateAsync(_model, CancellationToken.None);
            ResetForm();
            Snackbar.Add("Schedule created.", Severity.Success);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
        }
    }

    private async Task ToggleAsync(ScheduledTask task)
    {
        await SchedulerService.SetEnabledAsync(task.Id, !task.IsEnabled, CancellationToken.None);
        await LoadAsync();
    }

    private Task DeleteAsync(ScheduledTask task)
    {
        // Hide now, delete when the undo window closes.
        _tasks.Remove(task);
        Snackbar.AddUndo(
            $"Deleted schedule {task.Name}.",
            undo: () => InvokeAsync(async () =>
            {
                await LoadAsync();
                StateHasChanged();
            }),
            commit: () => InvokeAsync(async () =>
            {
                try
                {
                    await SchedulerService.DeleteAsync(task.Id, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Snackbar.Add(ex.Message, Severity.Error, options => options.RequireInteraction = true);
                    await LoadAsync();
                    StateHasChanged();
                }
            }));
        return Task.CompletedTask;
    }

    private void ResetForm()
    {
        _model = new();
        _scheduleTemplate = ScheduleTemplate.Daily;
        _hour = 4;
        _minute = 0;
        _intervalHours = 6;
        _weeklyDay = DayOfWeek.Monday;
    }

    private string BuildCronExpression()
    {
        _hour = Math.Clamp(_hour, 0, 23);
        _minute = Math.Clamp(_minute, 0, 59);
        _intervalHours = Math.Clamp(_intervalHours, 1, 24);

        return _scheduleTemplate switch
        {
            ScheduleTemplate.Daily => $"{_minute} {_hour} * * *",
            ScheduleTemplate.Weekdays => $"{_minute} {_hour} * * 1-5",
            ScheduleTemplate.Weekly => $"{_minute} {_hour} * * {(int)_weeklyDay}",
            ScheduleTemplate.EveryHours => $"0 */{_intervalHours} * * *",
            ScheduleTemplate.CustomCron => _model.CronExpression.Trim(),
            _ => _model.CronExpression.Trim()
        };
    }

    private string BuildScheduleDescription(string cronExpression)
    {
        var time = $"{_hour:00}:{_minute:00}";
        return _scheduleTemplate switch
        {
            ScheduleTemplate.Daily => $"Runs every day at {time}",
            ScheduleTemplate.Weekdays => $"Runs Monday to Friday at {time}",
            ScheduleTemplate.Weekly => $"Runs every {_weeklyDay} at {time}",
            ScheduleTemplate.EveryHours => $"Runs every {_intervalHours} hours",
            ScheduleTemplate.CustomCron => $"Runs on custom schedule {cronExpression}",
            _ => cronExpression
        };
    }

    private static string DescribeCron(string cronExpression) =>
        cronExpression.Trim() switch
        {
            var value when value.EndsWith(" * * *", StringComparison.Ordinal) && TryReadMinuteHour(value, out var minute, out var hour) =>
                $"Every day at {hour:00}:{minute:00}",
            var value when value.EndsWith(" * * 1-5", StringComparison.Ordinal) && TryReadMinuteHour(value, out var minute, out var hour) =>
                $"Monday to Friday at {hour:00}:{minute:00}",
            var value when value.StartsWith("0 */", StringComparison.Ordinal) && value.EndsWith(" * * *", StringComparison.Ordinal) =>
                $"Every {value.Split(' ')[1].TrimStart('*', '/')} hours",
            _ => cronExpression
        };

    private static bool TryReadMinuteHour(string cronExpression, out int minute, out int hour)
    {
        minute = 0;
        hour = 0;
        var parts = cronExpression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            && int.TryParse(parts[0], out minute)
            && int.TryParse(parts[1], out hour);
    }

    private static string FormatAction(ScheduledActionKind actionKind) => DisplayNames.Of(actionKind);


    private enum ScheduleTemplate
    {
        Daily,
        Weekdays,
        Weekly,
        EveryHours,
        CustomCron
    }
}
