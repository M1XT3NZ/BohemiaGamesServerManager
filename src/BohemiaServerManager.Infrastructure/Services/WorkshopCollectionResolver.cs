using System.Text.RegularExpressions;
using BohemiaServerManager.Core.Abstractions;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed partial class WorkshopCollectionResolver(HttpClient httpClient) : IWorkshopCollectionResolver
{
    public async Task<IReadOnlyList<string>> ResolveWorkshopIdsAsync(string collectionIdOrUrl, CancellationToken cancellationToken)
    {
        var collectionId = ExtractFirstId(collectionIdOrUrl)
            ?? throw new InvalidOperationException("Collection ID or URL must contain a numeric Workshop ID.");
        var url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={collectionId}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        return WorkshopLinkRegex()
            .Matches(html)
            .Select(x => x.Groups[1].Value)
            .Where(x => !string.Equals(x, collectionId, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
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
}
