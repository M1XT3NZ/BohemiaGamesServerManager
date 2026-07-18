using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class ReforgerWorkshopResolver(HttpClient httpClient) : IReforgerWorkshopResolver
{
    private const string WorkshopBaseUrl = "https://reforger.armaplatform.com/workshop";

    public async Task<ReforgerWorkshopSearchModel> SearchAsync(
        string search,
        int page,
        CancellationToken cancellationToken)
    {
        search = search.Trim();
        page = Math.Max(1, page);

        var query = string.IsNullOrWhiteSpace(search)
            ? $"?page={page}"
            : $"?search={Uri.EscapeDataString(search)}&page={page}";
        var response = await httpClient.GetAsync($"{WorkshopBaseUrl}{query}", cancellationToken);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = ExtractNextDataJson(html);
        var root = JsonNode.Parse(json)?.AsObject()
            ?? throw new InvalidOperationException("Reforger Workshop response did not contain valid page data.");
        var pageProps = root["props"]?["pageProps"] as JsonObject
            ?? throw new InvalidOperationException("Reforger Workshop response did not contain search data.");
        var assets = pageProps["assets"] as JsonObject
            ?? throw new InvalidOperationException("Reforger Workshop response did not contain search results.");

        var rows = (assets["rows"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(ToSearchResult)
            .ToArray()
            ?? [];

        return new ReforgerWorkshopSearchModel(
            pageProps["search"]?.GetValue<string>() ?? search,
            pageProps["page"]?.GetValue<int>() ?? page,
            assets["count"]?.GetValue<int>() ?? rows.Length,
            rows);
    }

    public async Task<IReadOnlyList<ReforgerWorkshopAssetModel>> ResolveWithDependenciesAsync(
        IEnumerable<string> addonIds,
        CancellationToken cancellationToken)
    {
        var ordered = new List<ReforgerWorkshopAssetModel>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var addonId in addonIds.Select(NormalizeAddonId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await AddWithDependenciesAsync(addonId, visited, ordered, cancellationToken);
        }

        return ordered;
    }

    public async Task<IReadOnlyList<ReforgerScenarioPresetModel>> ResolveScenariosAsync(
        string addonId,
        CancellationToken cancellationToken)
    {
        var asset = await ResolveAssetAsync(NormalizeAddonId(addonId), cancellationToken);
        return asset.Scenarios;
    }

    private async Task AddWithDependenciesAsync(
        string addonId,
        HashSet<string> visited,
        List<ReforgerWorkshopAssetModel> ordered,
        CancellationToken cancellationToken)
    {
        if (!visited.Add(addonId))
        {
            return;
        }

        var asset = await ResolveAssetAsync(addonId, cancellationToken);
        foreach (var dependencyId in asset.DependencyIds)
        {
            await AddWithDependenciesAsync(dependencyId, visited, ordered, cancellationToken);
        }

        ordered.Add(asset);
    }

    private async Task<ReforgerWorkshopAssetModel> ResolveAssetAsync(
        string addonId,
        CancellationToken cancellationToken)
    {
        var response = await httpClient.GetAsync($"{WorkshopBaseUrl}/{addonId}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException($"Reforger add-on {addonId} was not found in the official Workshop.");
        }

        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = ExtractNextDataJson(html);
        var root = JsonNode.Parse(json)?.AsObject()
            ?? throw new InvalidOperationException("Reforger Workshop response did not contain valid page data.");
        var asset = root["props"]?["pageProps"]?["asset"] as JsonObject
            ?? throw new InvalidOperationException("Reforger Workshop response did not contain asset data.");

        var id = asset["id"]?.GetValue<string>() ?? addonId;
        var name = asset["name"]?.GetValue<string>() ?? id;
        var latestVersion = (asset["versions"] as JsonArray)?
            .OfType<JsonObject>()
            .FirstOrDefault(x => x["published"]?.GetValue<bool>() != false && x["approved"]?.GetValue<bool>() != false);
        var version = latestVersion?["version"]?.GetValue<string>();
        var fileSize = latestVersion?["totalFileSize"]?.GetValue<long?>();
        var updatedAt = ReadDateTimeOffset(latestVersion?["updatedAt"]?.GetValue<string>());

        var dependencies = (asset["dependencies"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(x => x["asset"]?["id"]?.GetValue<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()
            ?? [];

        var scenarios = (asset["scenarios"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(x => new ReforgerScenarioPresetModel(
                id.ToUpperInvariant(),
                name,
                x["gameId"]?.GetValue<string>() ?? "",
                x["name"]?.GetValue<string>() ?? "",
                x["gameMode"]?.GetValue<string>(),
                x["playerCount"]?.GetValue<int?>()))
            .Where(x => !string.IsNullOrWhiteSpace(x.ScenarioId))
            .ToArray()
            ?? [];

        return new ReforgerWorkshopAssetModel(
            id.ToUpperInvariant(),
            name,
            version,
            fileSize,
            updatedAt,
            dependencies,
            scenarios);
    }

    private static ReforgerWorkshopSearchResultModel ToSearchResult(JsonObject row)
    {
        var id = row["id"]?.GetValue<string>() ?? "";
        var previews = row["previews"] as JsonArray;
        var previewUrl = previews?
            .OfType<JsonObject>()
            .Select(x => x["thumbnails"]?["image/jpeg"] as JsonArray)
            .Where(x => x is not null)
            .SelectMany(x => x!.OfType<JsonObject>())
            .OrderByDescending(x => x["width"]?.GetValue<int>() ?? 0)
            .Select(x => x["url"]?.GetValue<string>())
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
            ?? previews?
                .OfType<JsonObject>()
                .Select(x => x["url"]?.GetValue<string>())
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

        var tags = (row["tags"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(x => x["name"]?.GetValue<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .Take(6)
            .ToArray()
            ?? [];

        return new ReforgerWorkshopSearchResultModel(
            id.ToUpperInvariant(),
            row["name"]?.GetValue<string>() ?? id,
            row["summary"]?.GetValue<string>() ?? "",
            row["author"]?["username"]?.GetValue<string>(),
            row["currentVersionNumber"]?.GetValue<string>(),
            row["currentVersionSize"]?.GetValue<long?>(),
            row["dependencyTree"]?["gameVersion"]?.GetValue<string>(),
            row["subscriberCount"]?.GetValue<int>() ?? 0,
            row["ratingCount"]?.GetValue<int>() ?? 0,
            row["averageRating"]?.GetValue<double?>(),
            tags,
            previewUrl);
    }

    private static string ExtractNextDataJson(string html)
    {
        var match = NextDataRegex().Match(html);
        if (!match.Success)
        {
            throw new InvalidOperationException("Reforger Workshop response did not contain structured page data.");
        }

        return WebUtility.HtmlDecode(match.Groups["json"].Value);
    }

    private static DateTimeOffset? ReadDateTimeOffset(string? value) =>
        DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;

    private static string NormalizeAddonId(string value)
    {
        var match = AddonIdRegex().Match(value);
        if (!match.Success)
        {
            throw new InvalidOperationException("Reforger add-on ID must be a 16-character hexadecimal value.");
        }

        return match.Value.ToUpperInvariant();
    }

    [GeneratedRegex("<script id=\"__NEXT_DATA__\" type=\"application/json\">(?<json>.*?)</script>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex NextDataRegex();

    [GeneratedRegex("(?<![A-Fa-f0-9])[A-Fa-f0-9]{16}(?![A-Fa-f0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex AddonIdRegex();
}
