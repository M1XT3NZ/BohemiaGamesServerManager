using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public static class SteamCmdRetryPolicy
{
    public static int DefaultMaximumAttempts => SteamCmdRetrySettings.Default.NormalizedMaximumAttempts;
    public static TimeSpan DefaultRetryDelay => TimeSpan.FromSeconds(SteamCmdRetrySettings.Default.NormalizedRetryDelaySeconds);

    public static bool ShouldRetry(bool failed, SteamCmdFailure? failure, int attempt, SteamCmdRetrySettings settings)
    {
        if (!failed || attempt >= settings.NormalizedMaximumAttempts)
        {
            return false;
        }

        return failure is null || failure.Retryable;
    }

    public static string GetAttemptMessage(string operationName, int attempt, SteamCmdRetrySettings settings) =>
        settings.NormalizedMaximumAttempts == 1
            ? operationName
            : $"{operationName} Attempt {attempt} of {settings.NormalizedMaximumAttempts}.";

    public static string GetRetryMessage(SteamCmdFailure? failure, int nextAttempt, SteamCmdRetrySettings settings) =>
        $"SteamCMD reported a retryable failure. Retrying attempt {nextAttempt} of {settings.NormalizedMaximumAttempts} in {settings.NormalizedRetryDelaySeconds} seconds."
        + (failure is null ? "" : $" Last error: {failure.Message}");

    public static TimeSpan GetRetryDelay(SteamCmdRetrySettings settings) =>
        TimeSpan.FromSeconds(settings.NormalizedRetryDelaySeconds);
}
