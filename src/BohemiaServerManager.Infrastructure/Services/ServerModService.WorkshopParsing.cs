using System.Diagnostics;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ServerModService
{
    private static IReadOnlyList<string> ExtractFailedWorkshopIds(string line) =>
        Regex.Matches(line, @"(?:item|workshop item)\s+(?<id>\d+).*?(?:failed|failure)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(x => x.Groups["id"].Value)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string? ExtractFirstWorkshopId(string value) =>
        Regex.Match(value, @"\d+", RegexOptions.CultureInvariant) is { Success: true } match
            ? match.Value
            : null;

    private static bool IsSteamGuardRequired(string line) =>
        line.Contains("steam guard code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("two-factor code required", StringComparison.OrdinalIgnoreCase)
        || line.Contains("2fa code required", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldUseCachedSteamLogin(
        SteamCredentials credentials,
        string? steamGuardCode,
        SteamSessionStatus session,
        string steamCmdDirectory) =>
        string.IsNullOrWhiteSpace(steamGuardCode)
        && !string.Equals(credentials.LoginName, "anonymous", StringComparison.OrdinalIgnoreCase)
        && session.ValidatedAt is not null
        && string.Equals(session.LoginName, credentials.LoginName, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(session.SteamCmdDirectory)
        && string.Equals(Path.GetFullPath(session.SteamCmdDirectory), Path.GetFullPath(steamCmdDirectory), StringComparison.OrdinalIgnoreCase);

    private sealed record WorkshopUpdateResult(int UpdatedCount, int FailedCount);
}
