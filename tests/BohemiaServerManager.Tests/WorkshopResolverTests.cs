using System.Net;
using System.Text.Json;
using BohemiaServerManager.Infrastructure.Services;
using FluentAssertions;

namespace BohemiaServerManager.Tests;

public sealed class WorkshopResolverTests
{
    [Fact]
    public async Task WorkshopCollectionResolver_uses_steam_collection_details_api()
    {
        var handler = new RecordingHttpMessageHandler(async request =>
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync();

            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.ToString().Should().Contain("GetCollectionDetails");
            ParseForm(body)["collectioncount"].Should().Be("1");
            ParseForm(body)["publishedfileids[0]"].Should().Be("450814997");

            return JsonResponse("""
                {
                  "response": {
                    "collectiondetails": [
                      {
                        "publishedfileid": "450814997",
                        "children": [
                          { "publishedfileid": "843425103" },
                          { "publishedfileid": "843577117" },
                          { "publishedfileid": "843425103" }
                        ]
                      }
                    ]
                  }
                }
                """);
        });
        using var httpClient = new HttpClient(handler);
        var resolver = new WorkshopCollectionResolver(httpClient);

        var ids = await resolver.ResolveWorkshopIdsAsync(
            "https://steamcommunity.com/sharedfiles/filedetails/?id=450814997",
            CancellationToken.None);

        ids.Should().Equal("843425103", "843577117");
        handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SteamWorkshopFileMetadataResolver_splits_large_requests_into_batches()
    {
        var handler = new RecordingHttpMessageHandler(async request =>
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync();
            var form = ParseForm(body);
            var ids = form
                .Where(x => x.Key.StartsWith("publishedfileids[", StringComparison.Ordinal))
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => x.Value)
                .ToArray();

            form["itemcount"].Should().Be(ids.Length.ToString());
            ids.Length.Should().BeLessThanOrEqualTo(100);

            var payload = new
            {
                response = new
                {
                    publishedfiledetails = ids.Select(x => new
                    {
                        publishedfileid = x,
                        title = $"Resolved {x}",
                        file_size = 1000,
                        time_updated = 1_700_000_000
                    })
                }
            };

            return JsonResponse(JsonSerializer.Serialize(payload));
        });
        using var httpClient = new HttpClient(handler);
        var resolver = new SteamWorkshopFileMetadataResolver(httpClient);
        var requestedIds = Enumerable.Range(0, 205)
            .Select(x => (843425103 + x).ToString())
            .ToArray();

        var metadata = await resolver.ResolveAsync(requestedIds, CancellationToken.None);

        metadata.Keys.Should().BeEquivalentTo(requestedIds);
        handler.Requests.Should().HaveCount(3);
        handler.Requests.Select(x => ParseForm(x.Body)["itemcount"]).Should().Equal("100", "100", "5");
    }

    private static Dictionary<string, string> ParseForm(string body) =>
        body
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .ToDictionary(
                x => Uri.UnescapeDataString(x[0]).Replace("+", " ", StringComparison.Ordinal),
                x => x.Length == 2 ? Uri.UnescapeDataString(x[1]).Replace("+", " ", StringComparison.Ordinal) : "",
                StringComparer.Ordinal);

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    private sealed class RecordingHttpMessageHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> respondAsync) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri, body));

            return await respondAsync(request);
        }
    }
}
