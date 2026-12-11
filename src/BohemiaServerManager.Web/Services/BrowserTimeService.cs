using System.Globalization;
using Microsoft.JSInterop;

namespace BohemiaServerManager.Web.Services;

/// <summary>
/// Formats timestamps in the viewer's time zone and locale. Components render on the server,
/// so DateTimeOffset.ToLocalTime() would use the host's zone; this reads the browser's once per circuit.
/// </summary>
public sealed class BrowserTimeService
{
    private bool _initialized;

    public TimeZoneInfo TimeZone { get; private set; } = TimeZoneInfo.Local;

    public CultureInfo Culture { get; private set; } = CultureInfo.CurrentCulture;

    public event Action? Changed;

    public async Task InitializeAsync(IJSRuntime js)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        try
        {
            var info = await js.InvokeAsync<BrowserTimeInfo>("bsmBrowserTime");
            if (!string.IsNullOrWhiteSpace(info.TimeZone)
                && TimeZoneInfo.TryFindSystemTimeZoneById(info.TimeZone, out var zone))
            {
                TimeZone = zone;
            }

            if (!string.IsNullOrWhiteSpace(info.Locale))
            {
                try
                {
                    Culture = CultureInfo.GetCultureInfo(info.Locale);
                }
                catch (CultureNotFoundException)
                {
                }
            }

            Changed?.Invoke();
        }
        catch (JSException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    public DateTimeOffset ToViewerTime(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, TimeZone);

    public string Format(DateTimeOffset? value, string format = "g", string fallback = "-") =>
        value is null ? fallback : ToViewerTime(value.Value).ToString(format, Culture);

    private sealed record BrowserTimeInfo(string? TimeZone, string? Locale);
}
