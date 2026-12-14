using System.Net;
using KaroRail.Core.Api;
using KaroRail.Core.Models;

namespace KaroRail.Core.Tests;

public class RajaApiClientTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"GoTrains\":[]}", SearchResultKind.Ok)]
    [InlineData(HttpStatusCode.OK, "قطار یافت نشد", SearchResultKind.Empty)]
    [InlineData(HttpStatusCode.OK, "تعداد درخواست بیش از تعداد مجاز است", SearchResultKind.RateLimit)]
    [InlineData(HttpStatusCode.TooManyRequests, "Slow down", SearchResultKind.RateLimit)]
    [InlineData(HttpStatusCode.OK, "<html>maintenance</html>", SearchResultKind.ApiError)]
    [InlineData(HttpStatusCode.Forbidden, "<html><app-root></app-root></html>", SearchResultKind.Blocked)]
    [InlineData(HttpStatusCode.Forbidden, "\"invalid api-key\"", SearchResultKind.AuthExpired)]
    [InlineData(HttpStatusCode.Forbidden, "Access Denied", SearchResultKind.RateLimit)]
    public void ClassifyResponse_MapsRajaResponsesAccurately(HttpStatusCode status, string body, SearchResultKind expected)
    {
        var kind = RajaApiClient.ClassifyResponse(status, body);
        Assert.Equal(expected, kind);
    }

    [Fact]
    public void ParseTrains_DeduplicatesSameTrainKeyKeepingHighestSeatCount()
    {
        const string json = """
        {
          "GoTrains": [
            {
              "TrainNumber": "242",
              "ExitTime": "18:30",
              "TimeOfArrival": "06:15",
              "WagonType": "101",
              "WagonName": "4 تخته نوین",
              "WagonInfo": "کوپه ای",
              "CompanyName": "رجا",
              "Counting": 0,
              "CostDisplay": "9,500,000",
              "ShamsiDate": "1405/06/15"
            },
            {
              "TrainNumber": "242",
              "ExitTime": "18:30",
              "TimeOfArrival": "06:15",
              "WagonType": "101",
              "WagonName": "4 تخته نوین",
              "WagonInfo": "کوپه ای",
              "CompanyName": "رجا",
              "Counting": 3,
              "CostDisplay": "9,500,000",
              "ShamsiDate": "1405/06/15"
            }
          ]
        }
        """;

        var trains = RajaApiClient.ParseTrains(json);

        Assert.Single(trains);
        Assert.Equal("242|18:30|101", trains[0].TrainKey);
        Assert.Equal(3, trains[0].Counting);
    }

    [Fact]
    public async Task CredentialsProvider_ScrapesBundleAndXrsAndPersistsDiskCache()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "karorail-creds-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var cacheFile = Path.Combine(tempDir, "creds-cache.json");
            var handler = new StubHttpHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<html><app-root></app-root><script src=\"main-es2015.abc123def.js\"></script></html>")
                    };
                if (path == "/main-es2015.abc123def.js")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("e.setHeaders:{\"api-key\":\"scraped-key-999\"}")
                    };
                if (path == "/assets/File/xrs.json")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("\ufeff{\"Key\":\"xrs-pass-777\"}")
                    };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var accessor = new RajaHttpClientAccessor(() => new HttpClient(handler));
            var provider = new RajaCredentialsProvider(accessor, cacheFile);

            var (apiKey, passphrase) = await provider.GetAsync();

            Assert.Equal("scraped-key-999", apiKey);
            Assert.Equal("xrs-pass-777", passphrase);
            Assert.True(File.Exists(cacheFile));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task SearchTrainsAsync_RetriesOnceWhenAuthExpired()
    {
        var searchCalls = 0;
        var credRefreshCount = 0;
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("TrainListEq"))
            {
                searchCalls++;
                if (searchCalls == 1)
                    return new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = new StringContent("\"token expired\"")
                    };
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"GoTrains":[{"TrainNumber":"310","ExitTime":"20:00","TimeOfArrival":"07:00","WagonType":"2","WagonName":"6 تخته","WagonInfo":"","CompanyName":"رجا","Counting":2,"CostDisplay":"5,000,000","ShamsiDate":"1405/06/15"}]}""")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var creds = new StubCredsProvider(() =>
        {
            credRefreshCount++;
            return ("key-" + credRefreshCount, "passphrase-abc");
        });

        using var accessor = new RajaHttpClientAccessor(() => new HttpClient(handler));
        var client = new RajaApiClient(accessor, creds);

        var result = await client.SearchTrainsAsync(new TrainSearchQuery(189, 1, "14050615"));

        Assert.Equal(SearchResultKind.Ok, result.Kind);
        Assert.Single(result.Trains);
        Assert.Equal(2, searchCalls);
        Assert.Equal(2, credRefreshCount);
    }

    [Fact]
    public async Task CredentialsProvider_InvalidateClearsStaleDiskCacheWhenBundleFails()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "karorail-creds-inv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var cacheFile = Path.Combine(tempDir, "creds-cache.json");
            var bundleShouldFail = false;
            var handler = new StubHttpHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<html><app-root></app-root><script src=\"main-es2015.abc123def.js\"></script></html>")
                    };
                if (path == "/main-es2015.abc123def.js")
                {
                    if (bundleShouldFail)
                        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("e.setHeaders:{\"api-key\":\"stale-key-111\"}")
                    };
                }
                if (path == "/assets/File/xrs.json")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"Key\":\"xrs-pass-777\"}")
                    };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var accessor = new RajaHttpClientAccessor(() => new HttpClient(handler));
            var provider = new RajaCredentialsProvider(accessor, cacheFile);

            var (firstKey, _) = await provider.GetAsync();
            Assert.Equal("stale-key-111", firstKey);

            bundleShouldFail = true;
            provider.Invalidate();
            var (refreshedKey, _) = await provider.GetAsync(forceRefresh: true);
            Assert.NotEqual("stale-key-111", refreshedKey);
            Assert.True(provider.UsingFallbackKey);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    private sealed class StubCredsProvider(Func<(string, string)> factory) : IRajaCredentialsProvider
    {
        public Task<(string ApiKey, string Passphrase)> GetAsync(bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(factory());

        public void Invalidate() { }
    }
}
