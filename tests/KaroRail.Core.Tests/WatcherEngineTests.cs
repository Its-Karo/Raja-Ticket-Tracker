using KaroRail.Core.Api;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Storage;
using KaroRail.Core.Watcher;

namespace KaroRail.Core.Tests;

public class WatcherEngineTests
{
    private sealed class StubApiClient(Func<TrainSearchQuery, TrainSearchResult> responder) : IRajaApiClient
    {
        public List<TrainSearchQuery> Queries { get; } = [];

        public Task<TrainSearchResult> SearchTrainsAsync(TrainSearchQuery query, CancellationToken ct = default)
        {
            Queries.Add(query);
            return Task.FromResult(responder(query));
        }

        public Task<IReadOnlyList<Station>?> FetchLatestStationsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Station>?>(null);
    }

    private sealed class RecordingAlertDispatcher : IAlertDispatcher
    {
        public List<IReadOnlyList<TrackedTrainItem>> DispatchedAlerts { get; } = [];
        public bool IsAlarmActive { get; private set; }
        public event Action<bool>? AlarmStateChanged;

        public Task DispatchAvailableAsync(IReadOnlyList<TrackedTrainItem> availableItems, AppSettings settings, CancellationToken ct = default)
        {
            DispatchedAlerts.Add(availableItems);
            IsAlarmActive = true;
            AlarmStateChanged?.Invoke(true);
            return Task.CompletedTask;
        }

        public Task DispatchStartedAsync(int activeCount, AppSettings settings, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DispatchStoppedAsync(string reason, AppSettings settings, CancellationToken ct = default)
            => Task.CompletedTask;

        public void SilenceAlarm()
        {
            IsAlarmActive = false;
            AlarmStateChanged?.Invoke(false);
        }
    }

    private static TrainOption MakeTrain(string num, int counting, string exitTime = "18:00")
        => new($"{num}|{exitTime}|101", num, exitTime, "06:00", "101", "نوین", "۴ تخته", "رجا", counting, "8,000,000", "1405/06/15");

    [Fact]
    public async Task AddTrackedTrainAsync_InitializesMinSeatsFromPassengersAndDeduplicates()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we1-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new JsonAppStorage(dir);
            var api = new StubApiClient(_ => new TrainSearchResult(SearchResultKind.Ok, []));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts);
            await engine.InitializeAsync();

            var query = new TrainSearchQuery(189, 1, "14050615", Passengers: 2, TicketType.Family);
            var train = MakeTrain("242", 0);

            var first = await engine.AddTrackedTrainAsync(query, "مراغه", "تهران", train);
            var duplicate = await engine.AddTrackedTrainAsync(query, "مراغه", "تهران", train);

            Assert.Equal(2, first.MinSeats);
            Assert.Equal(first.Id, duplicate.Id);
            Assert.Single(engine.GetTrackingSnapshot());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_GroupsSameRouteAndDateIntoSingleApiCall()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we2-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            var api = new StubApiClient(_ => new TrainSearchResult(
                SearchResultKind.Ok,
                [MakeTrain("242", 0), MakeTrain("310", 0), MakeTrain("410", 2)],
                LatencyMs: 120));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, (_, _) => Task.CompletedTask, () => now);
            await engine.InitializeAsync();

            var query = new TrainSearchQuery(189, 1, "14050615", Passengers: 1, TicketType.Family);
            await engine.AddTrackedTrainAsync(query, "مراغه", "تهران", MakeTrain("242", 0));
            await engine.AddTrackedTrainAsync(query, "مراغه", "تهران", MakeTrain("310", 0));
            await engine.AddTrackedTrainAsync(query, "مراغه", "تهران", MakeTrain("410", 0));

            await engine.RunSingleCycleAsync();

            Assert.Single(api.Queries);
            Assert.Single(alerts.DispatchedAlerts);
            Assert.Equal("410", alerts.DispatchedAlerts[0][0].TrainNumber);
            Assert.Equal(120, engine.GetStatusSnapshot().LastLatencyMs);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_SpacesDistinctGroupsAndRespectsMinSeatsUpdates()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we3-" + Guid.NewGuid().ToString("N"));
        try
        {
            var delays = new List<TimeSpan>();
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);

            var storage = new JsonAppStorage(dir);
            var api = new StubApiClient(q =>
            {
                if (q.GoDate == "14050615")
                    return new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("242", 1)]);
                return new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("515", 0)]);
            });
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(
                api,
                new RajaHttpClientAccessor(),
                storage,
                alerts,
                (d, _) => { delays.Add(d); return Task.CompletedTask; },
                () => now);
            await engine.InitializeAsync();

            var item242 = await engine.AddTrackedTrainAsync(
                new TrainSearchQuery(189, 1, "14050615", Passengers: 2), "مراغه", "تهران", MakeTrain("242", 0));
            await engine.AddTrackedTrainAsync(
                new TrainSearchQuery(191, 448, "14050616", Passengers: 1), "مشهد", "ارومیه", MakeTrain("515", 0));

            await engine.RunSingleCycleAsync();
            Assert.Equal(2, api.Queries.Count);
            Assert.Single(delays);
            Assert.True(delays[0] >= TimeSpan.FromSeconds(3));
            Assert.Empty(alerts.DispatchedAlerts);

            await engine.UpdateMinSeatsAsync(item242.Id, 1);
            await engine.RunSingleCycleAsync();
            Assert.Single(alerts.DispatchedAlerts);

            now = now.AddMinutes(1);
            await engine.RunSingleCycleAsync();
            Assert.Single(alerts.DispatchedAlerts);

            now = now.AddMinutes(11);
            await engine.RunSingleCycleAsync();
            Assert.Equal(2, alerts.DispatchedAlerts.Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_ThreeGroupsPaceTwiceAndGlobalPauseMidCycleStopsRemaining()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we4-" + Guid.NewGuid().ToString("N"));
        try
        {
            var delays = new List<TimeSpan>();
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            WatcherEngine? engineRef = null;
            var callCount = 0;
            var api = new StubApiClient(q =>
            {
                callCount++;
                if (callCount == 1 && engineRef is not null)
                    engineRef.SetGlobalPausedAsync(true).GetAwaiter().GetResult();
                return new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("100", 3)]);
            });
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(
                api, new RajaHttpClientAccessor(), storage, alerts,
                (d, _) => { delays.Add(d); return Task.CompletedTask; },
                () => now);
            engineRef = engine;
            await engine.InitializeAsync();

            await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("100", 0));
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(191, 448, "14050616"), "مشهد", "ارومیه", MakeTrain("200", 0));
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(1, 21, "14050617"), "تهران", "اصفهان", MakeTrain("300", 0));

            await engine.RunSingleCycleAsync();
            Assert.Equal(1, callCount);
            Assert.Empty(alerts.DispatchedAlerts);

            await engine.SetGlobalPausedAsync(false);
            engineRef = null;
            callCount = 0;
            delays.Clear();
            await engine.RunSingleCycleAsync();
            Assert.Equal(3, callCount);
            Assert.Equal(2, delays.Count);
            Assert.All(delays, d => Assert.True(d >= TimeSpan.FromSeconds(3)));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_MidCycleItemRemovalSuppressesAlertAndDoesNotThrow()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we5-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            WatcherEngine? engineRef = null;
            Guid targetId = Guid.Empty;
            var api = new StubApiClient(_ =>
            {
                if (engineRef is not null && targetId != Guid.Empty)
                    engineRef.RemoveTrackedTrainAsync(targetId).GetAwaiter().GetResult();
                return new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("242", 4)]);
            });
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, nowProvider: () => now);
            engineRef = engine;
            await engine.InitializeAsync();

            var item = await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("242", 0));
            targetId = item.Id;

            await engine.RunSingleCycleAsync();
            Assert.Empty(engine.GetTrackingSnapshot());
            Assert.Empty(alerts.DispatchedAlerts);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task SilenceAlarm_RaisesStatusChangedImmediately()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we6-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            var api = new StubApiClient(_ => new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("242", 2)]));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, nowProvider: () => now);
            await engine.InitializeAsync();
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("242", 0));

            await engine.RunSingleCycleAsync();
            Assert.True(engine.GetStatusSnapshot().IsAlarmActive);

            var statusEvents = new List<WatcherStatusSnapshot>();
            engine.StatusChanged += s => statusEvents.Add(s);

            alerts.SilenceAlarm();

            Assert.Contains(statusEvents, s => !s.IsAlarmActive);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_AutoExpiresDepartedTrainWithoutPolling()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we7-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1405/06/15 == 2026-09-06; 18:00 Iran == 14:30 UTC; now = 15:00 UTC (past departure)
            var afterDepartureUtc = new DateTimeOffset(2026, 9, 6, 15, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            var api = new StubApiClient(_ => new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("242", 3)]));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, nowProvider: () => afterDepartureUtc);
            await engine.InitializeAsync();
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("242", 0));

            await engine.RunSingleCycleAsync();

            Assert.Empty(api.Queries);
            var snap = engine.GetTrackingSnapshot();
            Assert.Single(snap);
            Assert.Equal(TrackedStatus.Expired, snap[0].Status);
            Assert.True(snap[0].IsPaused);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_MatchesViaFallbackWhenExitTimeShiftsSlightly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we8-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            // Raja shifts ExitTime from 18:00 to 18:05
            var api = new StubApiClient(_ => new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("242", 2, "18:05")]));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, nowProvider: () => now);
            await engine.InitializeAsync();
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("242", 0, "18:00"));

            await engine.RunSingleCycleAsync();

            var item = Assert.Single(engine.GetTrackingSnapshot());
            Assert.Equal("242|18:05|101", item.TrainKey);
            Assert.Equal("18:05", item.ExitTime);
            Assert.Equal(2, item.LastCounting);
            Assert.Single(alerts.DispatchedAlerts);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_ToleratesSingleTransientErrorBeforeMarkingError()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we9-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            var api = new StubApiClient(_ => new TrainSearchResult(SearchResultKind.NetworkError, [], "timeout"));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, nowProvider: () => now);
            await engine.InitializeAsync();
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("242", 0));

            await engine.RunSingleCycleAsync();
            var afterFirst = Assert.Single(engine.GetTrackingSnapshot());
            Assert.Equal(TrackedStatus.Watching, afterFirst.Status);
            Assert.Equal(1, afterFirst.ConsecutiveErrors);

            await engine.RunSingleCycleAsync();
            var afterSecond = Assert.Single(engine.GetTrackingSnapshot());
            Assert.Equal(TrackedStatus.Error, afterSecond.Status);
            Assert.Equal(2, afterSecond.ConsecutiveErrors);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RunSingleCycleAsync_ConfirmBeforeAlertRequiresTwoConsecutiveHits()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-we10-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
            var storage = new JsonAppStorage(dir);
            var seats = 2;
            var api = new StubApiClient(_ => new TrainSearchResult(SearchResultKind.Ok, [MakeTrain("242", seats)]));
            var alerts = new RecordingAlertDispatcher();
            var engine = new WatcherEngine(api, new RajaHttpClientAccessor(), storage, alerts, nowProvider: () => now);
            await engine.InitializeAsync();
            await engine.UpdateSettingsAsync(new AppSettings { ConfirmBeforeAlert = true });
            await engine.AddTrackedTrainAsync(new TrainSearchQuery(189, 1, "14050615"), "مراغه", "تهران", MakeTrain("242", 0));

            // 1st hit: pending confirmation -> no alert yet
            await engine.RunSingleCycleAsync();
            Assert.Empty(alerts.DispatchedAlerts);
            Assert.Equal(TrackedStatus.Watching, engine.GetTrackingSnapshot()[0].Status);

            // 2nd consecutive hit: confirmed -> alert fires!
            await engine.RunSingleCycleAsync();
            Assert.Single(alerts.DispatchedAlerts);
            Assert.Equal(TrackedStatus.Available, engine.GetTrackingSnapshot()[0].Status);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
