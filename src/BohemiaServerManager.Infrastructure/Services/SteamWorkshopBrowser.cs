using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

/// <summary>
/// Searches the Steam Workshop (Arma 3, DayZ) through IPublishedFileService/QueryFiles.
/// Steam only offers Workshop search with a Web API key, which is read from the credential store.
/// </summary>
public sealed class SteamWorkshopBrowser(HttpClient httpClient, ISteamCredentialStore credentialStore) : ISteamWorkshopBrowser
{
    public const int PageSize = 24;
    private const string QueryFilesUrl = "https://api.steampowered.com/IPublishedFileService/QueryFiles/v1/";

    public async Task<SteamWorkshopSearchModel> SearchAsync(
        int workshopAppId,
        string search,
        SteamWorkshopSort sort,
        int page,
        CancellationToken cancellationToken)
    {
        var apiKey = await credentialStore.GetWebApiKeyAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Add a Steam Web API key in Settings to browse the Steam Workshop.");
        }

        search = search.Trim();
        page = Math.Max(1, page);
        var queryType = ToQueryType(sort, search);
        var query = new Dictionary<string, string>
        {
            ["key"] = apiKey,
            ["appid"] = workshopAppId.ToString(CultureInfo.InvariantCulture),
            ["query_type"] = ((int)queryType).ToString(CultureInfo.InvariantCulture),
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["numperpage"] = PageSize.ToString(CultureInfo.InvariantCulture),
            ["filetype"] = "0", // Items only: no collections, guides or artwork.
            ["return_tags"] = "true",
            ["return_previews"] = "true",
            ["return_short_description"] = "true",
            ["return_details"] = "true"
        };
        if (queryType == QueryType.RankedByTrend)
        {
            query["days"] = "7";
            query["include_recent_votes_only"] = "true";
        }

        if (!string.IsNullOrEmpty(search))
        {
            query["search_text"] = search;
        }

        var url = QueryFilesUrl + "?" + string.Join("&", query.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}"));
        using var response = await httpClient.GetAsync(url, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            throw new InvalidOperationException("Steam rejected the Web API key. Check it in Settings, or create a new one at steamcommunity.com/dev/apikey.");
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new InvalidOperationException("Steam is limiting Workshop requests right now. Wait a minute and search again.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"The Steam Workshop search failed ({(int)response.StatusCode}). Try again in a moment.");
        }

        var root = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))?["response"];
        var items = (root?["publishedfiledetails"] as JsonArray)?
            .OfType<JsonObject>()
            .Where(x => ReadInt(x["result"]) is null or 1)
            .Select(ToResult)
            .Where(x => !string.IsNullOrEmpty(x.WorkshopId))
            .ToArray()
            ?? [];

        return new SteamWorkshopSearchModel(search, page, PageSize, ReadInt(root?["total"]) ?? items.Length, items);
    }

    // EPublishedFileQueryType values from the Steamworks API.
    private enum QueryType
    {
        RankedByPublicationDate = 1,
        RankedByTrend = 3,
        RankedByTotalUniqueSubscriptions = 9,
        RankedByTextSearch = 12,
        RankedByLastUpdatedDate = 21
    }

    private static QueryType ToQueryType(SteamWorkshopSort sort, string search) => sort switch
    {
        SteamWorkshopSort.Relevance when !string.IsNullOrEmpty(search) => QueryType.RankedByTextSearch,
        SteamWorkshopSort.Relevance => QueryType.RankedByTrend,
        SteamWorkshopSort.Trending => QueryType.RankedByTrend,
        SteamWorkshopSort.MostSubscribed => QueryType.RankedByTotalUniqueSubscriptions,
        SteamWorkshopSort.RecentlyUpdated => QueryType.RankedByLastUpdatedDate,
        SteamWorkshopSort.Newest => QueryType.RankedByPublicationDate,
        _ => QueryType.RankedByTrend
    };

    private static SteamWorkshopSearchResultModel ToResult(JsonObject item)
    {
        var summary = ReadString(item["short_description"]) ?? ReadString(item["file_description"]) ?? "";
        var updated = ReadLong(item["time_updated"]);
        var tags = (item["tags"] as JsonArray)?
            .OfType<JsonObject>()
            .Select(x => ReadString(x["display_name"]) ?? ReadString(x["tag"]))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToArray()
            ?? [];

        return new SteamWorkshopSearchResultModel(
            ReadString(item["publishedfileid"]) ?? "",
            ReadString(item["title"]) ?? ReadString(item["publishedfileid"]) ?? "",
            StripBbCode(summary),
            ReadLong(item["file_size"]),
            ReadInt(item["subscriptions"]) ?? 0,
            updated is > 0 ? DateTimeOffset.FromUnixTimeSeconds(updated.Value) : null,
            tags,
            ReadString(item["preview_url"]));
    }

    // Workshop descriptions are BBCode; a card summary only needs the plain text.
    private static string StripBbCode(string text)
    {
        var plain = System.Text.RegularExpressions.Regex.Replace(text, @"\[/?[a-zA-Z0-9*]+(=[^\]]*)?\]", " ");
        plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s+", " ").Trim();
        return plain.Length > 220 ? plain[..217].TrimEnd() + "…" : plain;
    }

    private static string? ReadString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node?.ToString();

    private static long? ReadLong(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var number))
        {
            return number;
        }

        return value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static int? ReadInt(JsonNode? node) =>
        ReadLong(node) is { } number ? (int)Math.Clamp(number, int.MinValue, int.MaxValue) : null;
}
