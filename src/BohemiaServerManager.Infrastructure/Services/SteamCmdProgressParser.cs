using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public static partial class SteamCmdProgressParser
{
    public static SteamCmdProgress? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var percent = TryParsePercent(line);
        if (line.Contains("checking for available updates", StringComparison.OrdinalIgnoreCase))
        {
            return new SteamCmdProgress("Checking updates", percent);
        }

        if (line.Contains("verifying installation", StringComparison.OrdinalIgnoreCase)
            || line.Contains("validating", StringComparison.OrdinalIgnoreCase))
        {
            return new SteamCmdProgress("Validating", percent);
        }

        if (line.Contains("downloading", StringComparison.OrdinalIgnoreCase)
            || line.Contains("update state", StringComparison.OrdinalIgnoreCase))
        {
            return new SteamCmdProgress("Downloading", percent);
        }

        if (line.Contains("success!", StringComparison.OrdinalIgnoreCase)
            || line.Contains("operation completed", StringComparison.OrdinalIgnoreCase))
        {
            return new SteamCmdProgress("Completed", percent);
        }

        if (SteamCmdOutputClassifier.Classify(line) is not null)
        {
            return new SteamCmdProgress("Failed", percent);
        }

        return percent is null ? null : new SteamCmdProgress("Working", percent);
    }

    private static int? TryParsePercent(string line)
    {
        var match = PercentRegex().Match(line);
        if (!match.Success || !int.TryParse(match.Groups["percent"].Value, out var percent))
        {
            return null;
        }

        return Math.Clamp(percent, 0, 100);
    }

    [GeneratedRegex(@"\[\s*(?<percent>\d{1,3})%\]", RegexOptions.CultureInvariant)]
    private static partial Regex PercentRegex();
}
