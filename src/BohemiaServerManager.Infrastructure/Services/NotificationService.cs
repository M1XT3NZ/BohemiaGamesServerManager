using System.Net;
using System.Net.Http.Json;
using BohemiaServerManager.Core.Models;
using Microsoft.Extensions.Logging;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class NotificationService(
    HttpClient httpClient,
    ApplicationSettingsService applicationSettings,
    ILogger<NotificationService> logger)
{
    public async Task<NotificationTestResult> SendDiscordTestAsync(CancellationToken cancellationToken)
    {
        var settings = await applicationSettings.GetDiscordNotificationSettingsAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(settings.WebhookUrl))
        {
            return new NotificationTestResult(false, "Discord webhook URL is not configured.");
        }

        return await SendDiscordAsync(
            settings,
            "Bohemia Server Manager test notification",
            "Discord notifications are configured correctly.",
            cancellationToken);
    }

    public async Task NotifyServerEventAsync(
        string? serverName,
        string eventType,
        string severity,
        string message,
        CancellationToken cancellationToken)
    {
        try
        {
            var settings = await applicationSettings.GetDiscordNotificationSettingsAsync(cancellationToken);
            if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.WebhookUrl))
            {
                return;
            }

            var title = string.IsNullOrWhiteSpace(serverName)
                ? $"{severity}: {eventType}"
                : $"{severity}: {serverName} - {eventType}";
            var result = await SendDiscordAsync(settings, title, message, cancellationToken);
            if (!result.Succeeded)
            {
                logger.LogWarning("Discord notification failed for {EventType}: {Message}", eventType, result.Message);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Discord notification failed for {EventType}.", eventType);
        }
    }

    private async Task<NotificationTestResult> SendDiscordAsync(
        DiscordNotificationSettings settings,
        string title,
        string message,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(settings.WebhookUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return new NotificationTestResult(false, "Discord webhook URL must be a valid HTTP or HTTPS URL.");
        }

        var payload = new
        {
            username = string.IsNullOrWhiteSpace(settings.Username) ? DiscordNotificationSettings.Default.Username : settings.Username,
            avatar_url = string.IsNullOrWhiteSpace(settings.AvatarUrl) ? null : settings.AvatarUrl,
            embeds = new[]
            {
                new
                {
                    title,
                    description = message,
                    color = 0x8b5cf6,
                    timestamp = DateTimeOffset.UtcNow
                }
            }
        };

        using var response = await httpClient.PostAsJsonAsync(uri, payload, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.OK)
        {
            return new NotificationTestResult(true, "Discord test notification sent.");
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var detail = string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body;
        return new NotificationTestResult(false, $"Discord webhook returned {(int)response.StatusCode}: {detail}");
    }
}
