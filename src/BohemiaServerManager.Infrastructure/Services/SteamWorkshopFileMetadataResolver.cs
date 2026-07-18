using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamWorkshopFileMetadataResolver(HttpClient httpClient) : IWorkshopFileMetadataResolver
{
    private const int MaxPublishedFileDetailsBatchSize = 100;
    private const int MaxSteamApiAttempts = 4;
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan InterBatchDelay = TimeSpan.FromMilliseconds(250);

    public async Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveAsync(
        IEnumerable<string> workshopIds,
        CancellationToken cancellationToken)
    {
        var ids = workshopIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Where(x => x.All(char.IsDigit))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (ids.Length == 0)
        {
            return new Dictionary<string, WorkshopFileMetadata>(StringComparer.Ordinal);
        }

        var metadata = new Dictionary<string, WorkshopFileMetadata>(StringComparer.Ordinal);
        for (var offset = 0; offset < ids.Length; offset += MaxPublishedFileDetailsBatchSize)
        {
            var batch = ids
                .Skip(offset)
                .Take(MaxPublishedFileDetailsBatchSize)
                .ToArray();
            var batchMetadata = await ResolveBatchAsync(batch, cancellationToken);
            foreach (var item in batchMetadata)
            {
                metadata[item.Key] = item.Value;
            }

            if (offset + batch.Length < ids.Length)
            {
                await Task.Delay(InterBatchDelay, cancellationToken);
            }
        }

        return metadata;
    }

    private async Task<IReadOnlyDictionary<string, WorkshopFileMetadata>> ResolveBatchAsync(
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken)
    {
        var formValues = new List<KeyValuePair<string, string>>
        {
            new("itemcount", ids.Count.ToString())
        };
        for (var index = 0; index < ids.Count; index++)
        {
            formValues.Add(new KeyValuePair<string, string>($"publishedfileids[{index}]", ids[index]));
        }

        using var response = await PostFormWithRateLimitRetryAsync(
            "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/",
            formValues,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<PublishedFileDetailsResponse>(
            cancellationToken: cancellationToken);

        return (result?.Response?.PublishedFileDetails ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x.PublishedFileId))
            .ToDictionary(
                x => x.PublishedFileId!,
                x => new WorkshopFileMetadata(
                    x.PublishedFileId!,
                    string.IsNullOrWhiteSpace(x.Title) ? x.PublishedFileId! : x.Title!.Trim(),
                    x.FileSize,
                    ConvertUnixTime(x.TimeUpdated)),
                StringComparer.Ordinal);
    }

    private static DateTimeOffset? ConvertUnixTime(long? unixTime) =>
        unixTime is > 0 ? DateTimeOffset.FromUnixTimeSeconds(unixTime.Value) : null;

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

        throw new InvalidOperationException("Steam returned too many requests while resolving Workshop metadata.");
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

    private sealed class PublishedFileDetailsResponse
    {
        [JsonPropertyName("response")]
        public PublishedFileDetailsContainer? Response { get; set; }
    }

    private sealed class PublishedFileDetailsContainer
    {
        [JsonPropertyName("publishedfiledetails")]
        public List<PublishedFileDetailsItem> PublishedFileDetails { get; set; } = [];
    }

    private sealed class PublishedFileDetailsItem
    {
        [JsonPropertyName("publishedfileid")]
        public string? PublishedFileId { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("file_size")]
        public long? FileSize { get; set; }

        [JsonPropertyName("time_updated")]
        public long? TimeUpdated { get; set; }
    }
}
