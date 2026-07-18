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

    [Fact]
    public async Task ReforgerWorkshopResolver_parses_official_search_payload()
    {
        var handler = new RecordingHttpMessageHandler(request =>
        {
            request.Method.Should().Be(HttpMethod.Get);
            request.RequestUri!.ToString().Should().Contain("search=rhs");

            return Task.FromResult(HtmlResponse("""
                <!DOCTYPE html>
                <html>
                  <body>
                    <script id="__NEXT_DATA__" type="application/json">{
                      "props": {
                        "pageProps": {
                          "search": "rhs",
                          "page": 1,
                          "assets": {
                            "count": 1,
                            "rows": [
                              {
                                "id": "595F2BF2F44836FB",
                                "name": "RHS - Status Quo",
                                "summary": "RHS on Arma Reforger",
                                "currentVersionNumber": "0.15.5072",
                                "currentVersionSize": 203357810,
                                "subscriberCount": 31995,
                                "ratingCount": 9040,
                                "averageRating": 0.88,
                                "dependencyTree": { "gameVersion": "1.2.1.169" },
                                "author": { "username": "Red Hammer Studios" },
                                "tags": [{ "name": "RHS" }, { "name": "CHARACTERS" }],
                                "previews": [
                                  {
                                    "url": "https://example.test/full.jpg",
                                    "thumbnails": {
                                      "image/jpeg": [
                                        { "url": "https://example.test/small.jpg", "width": 288 },
                                        { "url": "https://example.test/large.jpg", "width": 576 }
                                      ]
                                    }
                                  }
                                ]
                              }
                            ]
                          }
                        }
                      }
                    }</script>
                  </body>
                </html>
                """));
        });
        using var httpClient = new HttpClient(handler);
        var resolver = new ReforgerWorkshopResolver(httpClient);

        var result = await resolver.SearchAsync("rhs", 1, CancellationToken.None);

        result.Search.Should().Be("rhs");
        result.TotalCount.Should().Be(1);
        result.Results.Should().ContainSingle();
        var item = result.Results[0];
        item.AddonId.Should().Be("595F2BF2F44836FB");
        item.Name.Should().Be("RHS - Status Quo");
        item.Author.Should().Be("Red Hammer Studios");
        item.Version.Should().Be("0.15.5072");
        item.GameVersion.Should().Be("1.2.1.169");
        item.Tags.Should().Equal("RHS", "CHARACTERS");
        item.PreviewImageUrl.Should().Be("https://example.test/large.jpg");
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

    private static HttpResponseMessage HtmlResponse(string html) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html")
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
