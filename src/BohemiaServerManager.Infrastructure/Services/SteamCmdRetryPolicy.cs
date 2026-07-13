using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public static class SteamCmdRetryPolicy
{
    public const int MaximumAttempts = 3;
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    public static bool ShouldRetry(bool failed, SteamCmdFailure? failure, int attempt)
    {
        if (!failed || attempt >= MaximumAttempts)
        {
            return false;
        }

        return failure is null || failure.Retryable;
    }

    public static string GetAttemptMessage(string operationName, int attempt) =>
        MaximumAttempts == 1
            ? operationName
            : $"{operationName} Attempt {attempt} of {MaximumAttempts}.";

    public static string GetRetryMessage(SteamCmdFailure? failure, int nextAttempt) =>
        $"SteamCMD reported a retryable failure. Retrying attempt {nextAttempt} of {MaximumAttempts} in {RetryDelay.TotalSeconds:0} seconds."
        + (failure is null ? "" : $" Last error: {failure.Message}");
}
