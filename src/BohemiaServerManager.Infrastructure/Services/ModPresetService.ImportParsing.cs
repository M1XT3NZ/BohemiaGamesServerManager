using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ModPresetService
{
    private static IReadOnlyList<string> ExtractWorkshopIds(string value, bool usesReforgerAddons) =>
        Regex.Matches(
                value,
                usesReforgerAddons ? @"(?<![A-Fa-f0-9])[A-Fa-f0-9]{16}(?![A-Fa-f0-9])" : @"\d{4,}",
                RegexOptions.CultureInvariant)
            .Select(x => usesReforgerAddons ? x.Value.ToUpperInvariant() : x.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string NormalizeWorkshopId(string workshopId, bool usesReforgerAddons)
    {
        workshopId = workshopId.Trim();
        if (usesReforgerAddons)
        {
            if (!Regex.IsMatch(workshopId, @"\A[A-Fa-f0-9]{16}\z", RegexOptions.CultureInvariant))
            {
                throw new InvalidOperationException("Reforger add-on ID must be a 16-character hexadecimal value.");
            }

            return workshopId.ToUpperInvariant();
        }

        if (string.IsNullOrWhiteSpace(workshopId) || !workshopId.All(char.IsDigit))
        {
            throw new InvalidOperationException("Workshop ID must contain digits only.");
        }

        return workshopId;
    }

    private static bool LooksLikeArma3LauncherPreset(string fileName, string content) =>
        fileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
        || content.Contains("arma:Type", StringComparison.OrdinalIgnoreCase)
        || content.Contains("ModContainer", StringComparison.OrdinalIgnoreCase);

    private static string? ExtractArma3PresetName(string html)
    {
        try
        {
            var document = XDocument.Parse(html, LoadOptions.PreserveWhitespace);
            var value = document
                .Descendants()
                .Where(x => string.Equals(x.Name.LocalName, "meta", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(x => string.Equals((string?)x.Attribute("name"), "arma:PresetName", StringComparison.OrdinalIgnoreCase))
                ?.Attribute("content")
                ?.Value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        catch
        {
            // Fall back to regex for launcher files that are not strict XML.
        }

        var match = Regex.Match(
            html,
            @"<meta[^>]+name\s*=\s*[""']arma:PresetName[""'][^>]+content\s*=\s*[""'](?<name>[^""']+)[""']",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? System.Net.WebUtility.HtmlDecode(match.Groups["name"].Value.Trim()) : null;
    }

    private static IReadOnlyList<ImportedWorkshopMod> ExtractArma3LauncherMods(string html)
    {
        try
        {
            var document = XDocument.Parse(html, LoadOptions.PreserveWhitespace);
            var items = document
                .Descendants()
                .Where(x => string.Equals(x.Name.LocalName, "tr", StringComparison.OrdinalIgnoreCase)
                    && string.Equals((string?)x.Attribute("data-type"), "ModContainer", StringComparison.OrdinalIgnoreCase))
                .Select(row =>
                {
                    var title = row
                        .Descendants()
                        .FirstOrDefault(x => string.Equals(x.Name.LocalName, "td", StringComparison.OrdinalIgnoreCase)
                            && string.Equals((string?)x.Attribute("data-type"), "DisplayName", StringComparison.OrdinalIgnoreCase))
                        ?.Value
                        .Trim();
                    var link = row
                        .Descendants()
                        .FirstOrDefault(x => string.Equals(x.Name.LocalName, "a", StringComparison.OrdinalIgnoreCase)
                            && string.Equals((string?)x.Attribute("data-type"), "Link", StringComparison.OrdinalIgnoreCase))
                        ?.Attribute("href")
                        ?.Value;
                    var workshopId = ExtractFirstWorkshopId(link ?? "");
                    return workshopId is null
                        ? null
                        : new ImportedWorkshopMod(workshopId, title ?? "", IsEnabled: true, IsServerSide: false, IsClientSide: true, IsHeadlessClientSide: false);
                })
                .Where(x => x is not null)
                .Cast<ImportedWorkshopMod>()
                .ToArray();
            if (items.Length > 0)
            {
                return items;
            }
        }
        catch
        {
            // Fall back to regex for launcher files that are not strict XML.
        }

        return Regex.Matches(
                html,
                @"<tr[^>]+data-type\s*=\s*[""']ModContainer[""'][^>]*>.*?<td[^>]+data-type\s*=\s*[""']DisplayName[""'][^>]*>(?<title>.*?)</td>.*?filedetails/\?id=(?<id>\d+)",
                RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)
            .Select(x => new ImportedWorkshopMod(
                x.Groups["id"].Value,
                StripTags(System.Net.WebUtility.HtmlDecode(x.Groups["title"].Value)).Trim(),
                IsEnabled: true,
                IsServerSide: false,
                IsClientSide: true,
                IsHeadlessClientSide: false))
            .ToArray();
    }

    private static string? ExtractFirstWorkshopId(string value)
    {
        var match = Regex.Match(value, @"(?:[?&]id=|^)(\d{4,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string StripTags(string value) =>
        Regex.Replace(value, "<.*?>", "", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private sealed record ImportedWorkshopMod(
        string WorkshopId,
        string Title,
        bool IsEnabled,
        bool IsServerSide,
        bool IsClientSide,
        bool IsHeadlessClientSide);
}
