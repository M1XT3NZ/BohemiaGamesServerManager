using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public static class SteamCmdOutputClassifier
{
    private static readonly Regex WorkshopFailurePattern = new(
        @"(?:download\s+item|workshop\s+item|item)\s+(?<id>\d+).*?(?:failed|failure)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static SteamCmdFailure? Classify(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        if (ContainsAny(
            line,
            "steam guard code required",
            "steam guard",
            "two-factor code required",
            "2fa code required",
            "check your email",
            "email with a steam guard code",
            "this computer has not been authenticated",
            "enter the code",
            "auth code"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.SteamGuardRequired,
                "Steam Guard approval is required. Enter the emailed Steam Guard code or approve the Steam Mobile prompt, then continue.",
                Retryable: true);
        }

        if (ContainsAny(line, "steam password was rejected", "invalid password", "incorrect login", "login failure", "password check failed"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.InvalidCredentials,
                "Steam rejected the saved username or password. Update the SteamCMD credentials in Settings and test the login again.",
                Retryable: false);
        }

        if (ContainsAny(line, "no subscription", "missing license", "license missing", "access denied", "not logged on"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.AccessDenied,
                "The Steam account does not have access to this app or content. Check account ownership, branch access, and login state.",
                Retryable: false);
        }

        var workshopId = ExtractWorkshopFailureId(line);
        if (workshopId is not null)
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.WorkshopItemUnavailable,
                $"Workshop item {workshopId} could not be downloaded. Check item visibility, account access, and game compatibility.",
                Retryable: true,
                WorkshopId: workshopId);
        }

        if (ContainsAny(line, "connection timeout", "timed out", "no connection", "network", "content servers unreachable", "try again later"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.Network,
                "SteamCMD reported a network or content server problem. Retry after connectivity is stable.",
                Retryable: true);
        }

        if (ContainsAny(line, "no space left", "not enough disk", "disk write failure", "disk full"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.DiskSpace,
                "SteamCMD could not write files because disk space is low or unavailable.",
                Retryable: false);
        }

        if (ContainsAny(line, "permission denied", "access is denied", "unauthorized access"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.Permission,
                "SteamCMD does not have permission to read or write one of the required folders.",
                Retryable: false);
        }

        if (ContainsAny(line, "steamcmd failed to start"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.ProcessStart,
                "SteamCMD could not be started. Check the configured SteamCMD folder and executable permissions.",
                Retryable: false);
        }

        if (ContainsAny(line, "steamcmd exited with code 7"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.BootstrapUpdate,
                "SteamCMD exited after updating or relaunching itself. This is usually transient on a fresh SteamCMD folder; retry the operation.",
                Retryable: true);
        }

        if (ContainsAny(line, "error!", " failed", "failed ", "failure", "exited with code"))
        {
            return new SteamCmdFailure(
                SteamCmdFailureKind.Unknown,
                "SteamCMD reported a failure. Check the detailed output for the exact Steam message.",
                Retryable: true);
        }

        return null;
    }

    private static bool ContainsAny(string line, params string[] patterns) =>
        patterns.Any(pattern => line.Contains(pattern, StringComparison.OrdinalIgnoreCase));

    private static string? ExtractWorkshopFailureId(string line)
    {
        var match = WorkshopFailurePattern.Match(line);
        return match.Success ? match.Groups["id"].Value : null;
    }
}
