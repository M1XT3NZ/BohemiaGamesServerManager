using System.Net.Http.Json;
using System.Text.Json.Serialization;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamWorkshopFileMetadataResolver(HttpClient httpClient) : IWorkshopFileMetadataResolver
{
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

        var formValues = new List<KeyValuePair<string, string>>
        {
            new("itemcount", ids.Length.ToString())
        };
        for (var index = 0; index < ids.Length; index++)
        {
            formValues.Add(new KeyValuePair<string, string>($"publishedfileids[{index}]", ids[index]));
        }

        using var content = new FormUrlEncodedContent(formValues);
        using var response = await httpClient.PostAsync(
            "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/",
            content,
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
