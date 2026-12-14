using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KaroRail.Core.Api;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Storage;
using KaroRail.Web;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace KaroRail.Core.Tests;

public class WebApiIntegrationTests
{
    private sealed class StubRajaApi : IRajaApiClient
    {
        public Task<TrainSearchResult> SearchTrainsAsync(TrainSearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new TrainSearchResult(SearchResultKind.Ok,
            [
                new TrainOption("242|18:30|101", "242", "18:30", "06:15", "101", "۴ تخته نوین", "کوپه‌ای", "رجا", 0, "9,500,000", "1405/06/15")
            ], LatencyMs: 42));

        public Task<IReadOnlyList<Station>?> FetchLatestStationsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Station>?>(null);
    }

    private sealed class NoopAlerts : IAlertDispatcher
    {
        public bool IsAlarmActive => false;
        public event Action<bool>? AlarmStateChanged;
        public Task DispatchAvailableAsync(IReadOnlyList<TrackedTrainItem> availableItems, AppSettings settings, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchStartedAsync(int activeCount, AppSettings settings, CancellationToken ct = default) => Task.CompletedTask;
        public Task DispatchStoppedAsync(string reason, AppSettings settings, CancellationToken ct = default) => Task.CompletedTask;
        public void SilenceAlarm() => AlarmStateChanged?.Invoke(false);
    }

    [Fact]
    public async Task WebApi_PrePopulatedStorageIsImmediatelyReadyBeforeFirstRequest()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "karorail-webinit-" + Guid.NewGuid().ToString("N"));
        var storage = new JsonAppStorage(tempDir);
        await storage.SaveSettingsAsync(new AppSettings { PollSeconds = 12 });
        await storage.SaveTrackingAsync(
        [
            new TrackedTrainItem
            {
                FromCode = 189, FromName = "مراغه", ToCode = 1, ToName = "تهران",
                GoDate = "14050615", TrainKey = "242|18:30|101", TrainNumber = "242",
                ExitTime = "18:30", WagonName = "نوین", MinSeats = 2
            }
        ]);

        await using var app = KaroWebServer.CreateApplication(
            [],
            configureOverrides: services =>
            {
                services.AddSingleton<IAppStorage>(_ => new JsonAppStorage(tempDir));
                services.AddSingleton<IRajaApiClient, StubRajaApi>();
                services.AddSingleton<IAlertDispatcher, NoopAlerts>();
            },
            listenUrl: "http://127.0.0.1:0");

        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            using var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.First()) };

            var tracking = await client.GetFromJsonAsync<List<TrackedTrainItem>>("/api/tracking");
            var settings = await client.GetFromJsonAsync<AppSettings>("/api/settings");
            var about = await client.GetFromJsonAsync<JsonElement>("/api/about");

            Assert.NotNull(tracking);
            Assert.Single(tracking);
            Assert.Equal("242", tracking[0].TrainNumber);
            Assert.Equal(12, settings!.PollSeconds);
            Assert.Equal("KaroRail", about.GetProperty("name").GetString());
            Assert.Equal("Karo", about.GetProperty("developer").GetString());
            Assert.Equal("MIT", about.GetProperty("license").GetString());
        }
        finally
        {
            await app.StopAsync();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task WebApi_SearchAndTrackLifecycle_WorksEndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "karorail-webtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        await using var app = KaroWebServer.CreateApplication(
            [],
            configureOverrides: services =>
            {
                services.AddSingleton<IAppStorage>(_ => new JsonAppStorage(tempDir));
                services.AddSingleton<IRajaApiClient, StubRajaApi>();
                services.AddSingleton<IAlertDispatcher, NoopAlerts>();
            },
            listenUrl: "http://127.0.0.1:0");

        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            var baseUrl = addresses.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var stations = await client.GetFromJsonAsync<List<Station>>("/api/stations?q=تهران");
            Assert.NotNull(stations);
            Assert.Contains(stations, s => s.Code == 1);

            var quickJson = await client.GetFromJsonAsync<JsonElement>("/api/calendar/quick");
            Assert.Equal(3, quickJson.GetArrayLength());

            var searchRes = await client.PostAsJsonAsync("/api/search", new TrainSearchQuery(189, 1, "14050615", 2, TicketType.Family));
            searchRes.EnsureSuccessStatusCode();
            var searchPayload = await searchRes.Content.ReadFromJsonAsync<JsonElement>();
            var firstTrain = searchPayload.GetProperty("trains")[0];
            Assert.False(firstTrain.GetProperty("isTracked").GetBoolean());

            var addRes = await client.PostAsJsonAsync("/api/tracking", new
            {
                fromCode = 189,
                fromName = "مراغه",
                toCode = 1,
                toName = "تهران",
                goDate = "14050615",
                passengers = 2,
                ticketType = "Family",
                train = new
                {
                    trainKey = "242|18:30|101",
                    trainNumber = "242",
                    exitTime = "18:30",
                    arrivalTime = "06:15",
                    wagonType = "101",
                    wagonName = "۴ تخته نوین",
                    wagonInfo = "کوپه‌ای",
                    companyName = "رجا",
                    counting = 0,
                    costDisplay = "9,500,000",
                    shamsiDate = "1405/06/15"
                }
            });
            addRes.EnsureSuccessStatusCode();
            var added = await addRes.Content.ReadFromJsonAsync<TrackedTrainItem>();
            Assert.NotNull(added);
            Assert.Equal(2, added!.MinSeats);

            var searchRes2 = await client.PostAsJsonAsync("/api/search", new TrainSearchQuery(189, 1, "14050615", 2, TicketType.Family));
            var searchPayload2 = await searchRes2.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(searchPayload2.GetProperty("trains")[0].GetProperty("isTracked").GetBoolean());

            var patchRes = await client.PatchAsJsonAsync($"/api/tracking/{added.Id}", new { minSeats = 1 });
            patchRes.EnsureSuccessStatusCode();
            var patched = await patchRes.Content.ReadFromJsonAsync<TrackedTrainItem>();
            Assert.Equal(1, patched!.MinSeats);

            var pauseRes = await client.PatchAsync($"/api/tracking/{added.Id}/pause", null);
            pauseRes.EnsureSuccessStatusCode();
            var delRes = await client.DeleteAsync($"/api/tracking/{added.Id}");
            delRes.EnsureSuccessStatusCode();

            var badSettings = new AppSettings { PollSeconds = 2 };
            var putRes = await client.PutAsJsonAsync("/api/settings", badSettings);
            Assert.Equal(HttpStatusCode.BadRequest, putRes.StatusCode);

            foreach (var asset in new[] { "/", "/favicon.svg", "/css/tokens.css", "/css/app.css", "/js/app.js", "/lib/signalr.min.js", "/fonts/Vazirmatn-Regular.woff2" })
            {
                var assetRes = await client.GetAsync(asset);
                Assert.Equal(HttpStatusCode.OK, assetRes.StatusCode);
            }

            var html = await client.GetStringAsync("/");
            Assert.Contains("KaroRail", html, StringComparison.Ordinal);
            var resources = typeof(KaroWebServer).Assembly.GetManifestResourceNames();
            Assert.Contains("wwwroot/index.html", resources);
            Assert.Contains("wwwroot/css/app.css", resources);
            Assert.Contains("wwwroot/js/app.js", resources);
        }
        finally
        {
            await app.StopAsync();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
