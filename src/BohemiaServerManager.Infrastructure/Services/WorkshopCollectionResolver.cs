using System.Text.RegularExpressions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using BohemiaServerManager.Core.Abstractions;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class WorkshopCollectionResolver(HttpClient httpClient) : IWorkshopCollectionResolver
{
    private const int MaxSteamApiAttempts = 4;
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyList<string>> ResolveWorkshopIdsAsync(string collectionIdOrUrl, CancellationToken cancellationToken)
    {
        var collectionId = ExtractFirstId(collectionIdOrUrl)
            ?? throw new InvalidOperationException("Collection ID or URL must contain a numeric Workshop ID.");

        var apiIds = await ResolveWorkshopIdsFromApiAsync(collectionId, cancellationToken);
        if (apiIds.Count > 0)
        {
            return apiIds;
        }

        return await ResolveWorkshopIdsFromCommunityPageAsync(collectionId, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ResolveWorkshopIdsFromApiAsync(
        string collectionId,
        CancellationToken cancellationToken)
    {
        using var response = await PostFormWithRateLimitRetryAsync(
            "https://api.steampowered.com/ISteamRemoteStorage/GetCollectionDetails/v1/",
            [
                new("collectioncount", "1"),
                new("publishedfileids[0]", collectionId)
            ],
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<CollectionDetailsResponse>(
            cancellationToken: cancellationToken);

        return (result?.Response?.CollectionDetails ?? [])
            .SelectMany(x => x.Children ?? [])
            .Select(x => x.PublishedFileId)
            .Where(x => !string.IsNullOrWhiteSpace(x) && x.All(char.IsDigit))
            .Select(x => x!)
            .Where(x => !string.Equals(x, collectionId, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private async Task<IReadOnlyList<string>> ResolveWorkshopIdsFromCommunityPageAsync(
        string collectionId,
        CancellationToken cancellationToken)
    {
        var url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={collectionId}";
        using var response = await GetWithRateLimitRetryAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        return WorkshopLinkRegex()
            .Matches(html)
            .Select(x => x.Groups[1].Value)
            .Where(x => !string.Equals(x, collectionId, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private async Task<HttpResponseMessage> PostFormWithRateLimitRetryAsync(
        string url,
        IReadOnlyList<KeyValuePair<string, string>> formValues,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSteamApiAttempts; attempt++)
        {
            using var content = new FormUrlEncodedContent(formValues);
            var response = await httpClient.PostAsync(url, content, cancellationToken);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt == MaxSteamApiAttempts)
            {
                return response;
            }

            response.Dispose();
            await DelayBeforeRetryAsync(response, attempt, cancellationToken);
        }

        throw new InvalidOperationException("Steam returned too many requests while resolving the Workshop collection.");
    }

    private async Task<HttpResponseMessage> GetWithRateLimitRetryAsync(string url, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSteamApiAttempts; attempt++)
        {
            var response = await httpClient.GetAsync(url, cancellationToken);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt == MaxSteamApiAttempts)
            {
                return response;
            }

            response.Dispose();
            await DelayBeforeRetryAsync(response, attempt, cancellationToken);
        }

        throw new InvalidOperationException("Steam returned too many requests while resolving the Workshop collection.");
    }

    private static Task DelayBeforeRetryAsync(
        HttpResponseMessage response,
        int attempt,
        CancellationToken cancellationToken)
    {
        var retryAfter = response.Headers.RetryAfter?.Delta;
        var delay = retryAfter.HasValue && retryAfter.Value > TimeSpan.Zero
            ? retryAfter.Value
            : TimeSpan.FromTicks(DefaultRetryDelay.Ticks * attempt);

        return Task.Delay(delay, cancellationToken);
    }

    private static string? ExtractFirstId(string value)
    {
        var match = IdRegex().Match(value);
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"(?:[?&]id=|^)(\d{4,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"sharedfiles/filedetails/\?id=(\d{4,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WorkshopLinkRegex();

    private sealed class CollectionDetailsResponse
    {
        [JsonPropertyName("response")]
        public CollectionDetailsContainer? Response { get; set; }
    }

    private sealed class CollectionDetailsContainer
    {
        [JsonPropertyName("collectiondetails")]
        public List<CollectionDetailsItem> CollectionDetails { get; set; } = [];
    }

    private sealed class CollectionDetailsItem
    {
        [JsonPropertyName("children")]
        public List<CollectionChild>? Children { get; set; }
    }

    private sealed class CollectionChild
    {
        [JsonPropertyName("publishedfileid")]
        public string? PublishedFileId { get; set; }
    }
}
