using KaroRail.Core.Api;
using KaroRail.Core.Dates;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Storage;

namespace KaroRail.Core.Watcher;

public sealed class WatcherEngine
{
    public static readonly TimeSpan MinInterRequestGap = TimeSpan.FromSeconds(3);

    private readonly IRajaApiClient _apiClient;
    private readonly RajaHttpClientAccessor _httpAccessor;
    private readonly IAppStorage _storage;
    private readonly IAlertDispatcher _alerts;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly SemaphoreSlim _stateGate = new(1, 1);

    private List<TrackedTrainItem> _items = [];
    private AppSettings _settings = new();
    private bool _isGlobalPaused;
    private bool _isPollingNow;
    private DateTimeOffset? _lastCycleAt;
    private DateTimeOffset? _nextCheckAt;
    private string? _lastError;
    private int _consecutiveErrors;
    private long _lastLatencyMs;
    private int _totalChecks;
    private SearchResultKind? _lastCycleKind;
    private bool _initialized;
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource? _cycleCts;
    private Task? _loopTask;

    public WatcherEngine(
        IRajaApiClient apiClient,
        RajaHttpClientAccessor httpAccessor,
        IAppStorage storage,
        IAlertDispatcher alerts,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Func<DateTimeOffset>? nowProvider = null)
    {
        _apiClient = apiClient;
        _httpAccessor = httpAccessor;
        _storage = storage;
        _alerts = alerts;
        _delayAsync = delayAsync ?? Task.Delay;
        _nowProvider = nowProvider ?? (() => DateTimeOffset.UtcNow);
        _alerts.AlarmStateChanged += _ => NotifyStatusChanged();
    }

    public event Action<IReadOnlyList<TrackedTrainItem>>? TrackingListChanged;
    public event Action<WatcherStatusSnapshot>? StatusChanged;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized)
                return;
            _settings = await _storage.LoadSettingsAsync().ConfigureAwait(false);
            _items = (await _storage.LoadTrackingAsync().ConfigureAwait(false)).ToList();
            _httpAccessor.UpdateProxy(_settings.RajaProxyUrl);
            _initialized = true;
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyTrackingChanged();
        NotifyStatusChanged();
    }

    public IReadOnlyList<TrackedTrainItem> GetTrackingSnapshot()
    {
        _stateGate.Wait();
        try
        {
            return _items.Select(CloneItem).ToList();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public AppSettings GetSettingsSnapshot()
    {
        _stateGate.Wait();
        try
        {
            return CloneSettings(_settings);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public WatcherStatusSnapshot GetStatusSnapshot()
    {
        _stateGate.Wait();
        try
        {
            return BuildStatusSnapshotLocked();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public async Task<TrackedTrainItem> AddTrackedTrainAsync(
        TrainSearchQuery query,
        string fromName,
        string toName,
        TrainOption train,
        CancellationToken ct = default)
    {
        TrackedTrainItem result;
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var existing = _items.FirstOrDefault(x =>
                x.FromCode == query.FromCode &&
                x.ToCode == query.ToCode &&
                x.GoDate == query.GoDate &&
                x.Passengers == query.Passengers &&
                x.TicketType == query.TicketType &&
                string.Equals(x.TrainKey, train.TrainKey, StringComparison.Ordinal));

            if (existing is not null)
            {
                if (existing.IsPaused || existing.Status == TrackedStatus.Expired)
                {
                    existing.IsPaused = false;
                    existing.ConsecutiveErrors = 0;
                    existing.PendingConfirmHits = 0;
                    existing.LastError = null;
                    existing.Status = train.Counting >= existing.MinSeats ? TrackedStatus.Available : TrackedStatus.Watching;
                    await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
                }
                result = CloneItem(existing);
            }
            else
            {
                var minSeats = Math.Clamp(query.Passengers, 1, 20);
                var item = new TrackedTrainItem
                {
                    Id = Guid.NewGuid(),
                    FromCode = query.FromCode,
                    FromName = fromName,
                    ToCode = query.ToCode,
                    ToName = toName,
                    GoDate = query.GoDate,
                    Passengers = Math.Clamp(query.Passengers, 1, 6),
                    TicketType = query.TicketType,
                    TrainKey = train.TrainKey,
                    TrainNumber = train.TrainNumber,
                    ExitTime = train.ExitTime,
                    ArrivalTime = train.ArrivalTime,
                    WagonType = train.WagonType,
                    WagonName = train.WagonName,
                    WagonInfo = train.WagonInfo,
                    CompanyName = train.CompanyName,
                    MinSeats = minSeats,
                    IsPaused = false,
                    Status = train.Counting >= minSeats ? TrackedStatus.Available : TrackedStatus.Watching,
                    LastCounting = train.Counting,
                    PreviousCounting = train.Counting,
                    LastCostDisplay = train.CostDisplay,
                    CreatedAt = _nowProvider()
                };
                _items.Insert(0, item);
                await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
                _storage.AppendLog("INFO",
                    $"قطار {item.TrainNumber} ({fromName} ← {toName}، {JalaliDateService.ToDisplayDate(item.GoDate)}) به لیست یادآوری اضافه شد.");
                result = CloneItem(item);
            }
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyTrackingChanged();
        NotifyStatusChanged();
        return result;
    }

    public async Task<TrackedTrainItem?> UpdateMinSeatsAsync(Guid id, int minSeats, CancellationToken ct = default)
    {
        TrackedTrainItem? updated = null;
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var item = _items.FirstOrDefault(x => x.Id == id);
            if (item is null)
                return null;

            item.MinSeats = Math.Clamp(minSeats, 1, 20);
            item.PendingConfirmHits = 0;
            if (!item.IsPaused && item.Status != TrackedStatus.Expired)
                item.Status = item.LastCounting >= item.MinSeats ? TrackedStatus.Available : TrackedStatus.Watching;
            await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
            updated = CloneItem(item);
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyTrackingChanged();
        return updated;
    }

    public async Task<TrackedTrainItem?> SetPausedAsync(Guid id, bool isPaused, CancellationToken ct = default)
    {
        TrackedTrainItem? updated = null;
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var item = _items.FirstOrDefault(x => x.Id == id);
            if (item is null)
                return null;

            item.IsPaused = isPaused;
            if (isPaused)
            {
                item.Status = TrackedStatus.Paused;
            }
            else
            {
                item.ConsecutiveErrors = 0;
                item.PendingConfirmHits = 0;
                item.LastError = null;
                item.Status = item.LastCounting >= item.MinSeats ? TrackedStatus.Available : TrackedStatus.Watching;
            }
            await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
            updated = CloneItem(item);
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyTrackingChanged();
        NotifyStatusChanged();
        return updated;
    }

    public async Task<bool> RemoveTrackedTrainAsync(Guid id, CancellationToken ct = default)
    {
        bool removed;
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var idx = _items.FindIndex(x => x.Id == id);
            if (idx < 0)
                return false;

            var num = _items[idx].TrainNumber;
            _items.RemoveAt(idx);
            await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
            _storage.AppendLog("INFO", $"قطار {num} از لیست یادآوری حذف شد.");
            removed = true;
        }
        finally
        {
            _stateGate.Release();
        }

        if (removed)
        {
            NotifyTrackingChanged();
            NotifyStatusChanged();
        }
        return removed;
    }

    public async Task ClearAllAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _items.Clear();
            await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
            _storage.AppendLog("INFO", "تمام موارد لیست یادآوری پاک شد.");
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyTrackingChanged();
        NotifyStatusChanged();
    }

    public async Task SetAllPausedAsync(bool isPaused, CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var item in _items)
            {
                if (item.Status == TrackedStatus.Expired && !isPaused)
                    continue;
                item.IsPaused = isPaused;
                if (isPaused)
                {
                    item.Status = TrackedStatus.Paused;
                }
                else
                {
                    item.ConsecutiveErrors = 0;
                    item.PendingConfirmHits = 0;
                    item.LastError = null;
                    item.Status = item.LastCounting >= item.MinSeats ? TrackedStatus.Available : TrackedStatus.Watching;
                }
            }
            await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
            _storage.AppendLog("INFO", isPaused ? "همه قطارهای لیست متوقف شدند." : "همه قطارهای لیست فعال شدند.");
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyTrackingChanged();
        NotifyStatusChanged();
    }

    public async Task SetGlobalPausedAsync(bool isPaused, CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _isGlobalPaused = isPaused;
            if (isPaused)
            {
                _nextCheckAt = null;
                try { _cycleCts?.Cancel(); } catch { }
            }
            _storage.AppendLog("INFO", isPaused ? "پایش سراسری متوقف شد." : "پایش سراسری از سر گرفته شد.");
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyStatusChanged();
    }

    public async Task UpdateSettingsAsync(AppSettings newSettings, CancellationToken ct = default)
    {
        await _storage.SaveSettingsAsync(newSettings).ConfigureAwait(false);
        var normalized = await _storage.LoadSettingsAsync().ConfigureAwait(false);

        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _settings = normalized;
            _httpAccessor.UpdateProxy(_settings.RajaProxyUrl);
            _storage.AppendLog("INFO", "تنظیمات برنامه ذخیره و اعمال شد.");
        }
        finally
        {
            _stateGate.Release();
        }

        NotifyStatusChanged();
    }

    public void StartBackgroundLoop()
    {
        if (_loopTask is not null && !_loopTask.IsCompleted)
            return;

        _loopCts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunBackgroundLoopAsync(_loopCts.Token));
    }

    public async Task StopAsync(string reason = "خروج از برنامه")
    {
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
            if (_loopTask is not null)
            {
                try { await _loopTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
            _loopCts.Dispose();
            _loopCts = null;
        }

        _alerts.SilenceAlarm();
        var settings = GetSettingsSnapshot();
        await _alerts.DispatchStoppedAsync(reason, settings, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task RunSingleCycleAsync(CancellationToken ct = default)
    {
        List<TrackedTrainItem> activeSnapshot = [];
        AppSettings settings;
        CancellationTokenSource linkedCts;
        bool expiredAny = false;

        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_isGlobalPaused)
                return;

            var utcNow = _nowProvider().UtcDateTime;
            foreach (var item in _items)
            {
                if (!item.IsPaused && item.Status != TrackedStatus.Expired &&
                    JalaliDateService.IsDeparturePassed(item.GoDate, item.ExitTime, utcNow))
                {
                    item.Status = TrackedStatus.Expired;
                    item.IsPaused = true;
                    item.LastError = null;
                    expiredAny = true;
                    _storage.AppendLog("INFO", $"قطار {item.TrainNumber} ({JalaliDateService.ToDisplayDate(item.GoDate)}) منقضی شد (زمان حرکت سپری شده است).");
                }
            }
            if (expiredAny)
                await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);

            settings = CloneSettings(_settings);
            activeSnapshot = _items.Where(x => !x.IsPaused && x.Status != TrackedStatus.Expired).Select(CloneItem).ToList();
            if (activeSnapshot.Count == 0)
                return;

            _isPollingNow = true;
            _nextCheckAt = null;
            _cycleCts?.Dispose();
            _cycleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts = _cycleCts;
        }
        finally
        {
            _stateGate.Release();
            if (expiredAny)
                NotifyTrackingChanged();
            if (expiredAny || activeSnapshot.Count > 0)
                NotifyStatusChanged();
        }

        var cycleToken = linkedCts.Token;
        var alertsToDispatch = new List<TrackedTrainItem>();
        string? cycleError = null;
        SearchResultKind? cycleKind = null;
        long lastLatency = 0;

        try
        {
            var groups = activeSnapshot
                .GroupBy(x => new TrainSearchQuery(x.FromCode, x.ToCode, x.GoDate, x.Passengers, x.TicketType))
                .ToList();

            for (var i = 0; i < groups.Count; i++)
            {
                if (cycleToken.IsCancellationRequested || IsGlobalPausedFast())
                    break;

                if (i > 0)
                    await _delayAsync(MinInterRequestGap, cycleToken).ConfigureAwait(false);

                if (cycleToken.IsCancellationRequested || IsGlobalPausedFast())
                    break;

                var group = groups[i];
                var result = await _apiClient.SearchTrainsAsync(group.Key, cycleToken).ConfigureAwait(false);
                var now = _nowProvider();
                lastLatency = result.LatencyMs;
                cycleKind = result.Kind;

                await _stateGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (_isGlobalPaused)
                        break;

                    _totalChecks++;
                    _lastLatencyMs = result.LatencyMs;
                    _lastCycleKind = result.Kind;

                    if (result.Kind is SearchResultKind.Ok or SearchResultKind.Empty)
                    {
                        var byKey = result.Trains.ToDictionary(t => t.TrainKey, StringComparer.Ordinal);

                        foreach (var snapItem in group)
                        {
                            var live = _items.FirstOrDefault(x => x.Id == snapItem.Id);
                            if (live is null || live.IsPaused || live.Status == TrackedStatus.Expired)
                                continue;

                            var previousCounting = live.LastCounting;
                            var previousHits = live.PendingConfirmHits;
                            live.PreviousCounting = previousCounting;
                            live.ConsecutiveErrors = 0;
                            live.CheckCount++;
                            live.LastLatencyMs = result.LatencyMs;
                            live.LastCheckedAt = now;
                            live.LastError = null;

                            var found = FindTrainMatch(byKey, result.Trains, live);
                            if (found is not null)
                            {
                                // Sync key/time if matched via fallback after minor schedule update.
                                live.TrainKey = found.TrainKey;
                                live.ExitTime = found.ExitTime;
                                live.LastCounting = found.Counting;
                                live.LastCostDisplay = found.CostDisplay;
                            }
                            else
                            {
                                live.LastCounting = 0;
                            }

                            var meetsThreshold = live.LastCounting >= live.MinSeats;
                            if (meetsThreshold)
                            {
                                live.PendingConfirmHits++;
                                live.LastAvailableAt = now;
                                var confirmed = !settings.ConfirmBeforeAlert || live.PendingConfirmHits >= 2;
                                live.Status = confirmed ? TrackedStatus.Available : TrackedStatus.Watching;

                                var wasAlertEligible = previousCounting >= live.MinSeats &&
                                                       (!settings.ConfirmBeforeAlert || previousHits >= 2);
                                var cooldownElapsed = live.LastAlertAt is null ||
                                    (now - live.LastAlertAt.Value) >= TimeSpan.FromMinutes(settings.AlertRepeatMinutes);

                                if (confirmed && (!wasAlertEligible || cooldownElapsed))
                                {
                                    live.LastAlertAt = now;
                                    alertsToDispatch.Add(CloneItem(live));
                                }
                            }
                            else
                            {
                                live.PendingConfirmHits = 0;
                                live.Status = TrackedStatus.Watching;
                            }
                        }
                    }
                    else
                    {
                        var errText = result.ErrorMessage ?? result.Kind.ToString();
                        cycleError ??= errText;
                        var immediateError = result.Kind is SearchResultKind.RateLimit or SearchResultKind.Blocked;

                        foreach (var snapItem in group)
                        {
                            var live = _items.FirstOrDefault(x => x.Id == snapItem.Id);
                            if (live is null || live.IsPaused || live.Status == TrackedStatus.Expired)
                                continue;

                            live.ConsecutiveErrors++;
                            live.CheckCount++;
                            live.LastLatencyMs = result.LatencyMs;
                            live.LastCheckedAt = now;
                            live.LastError = errText;

                            // Tolerate 1 transient network/API glitch before switching card status to Error.
                            if (immediateError || live.ConsecutiveErrors >= 2)
                                live.Status = TrackedStatus.Error;
                        }
                        _storage.AppendLog("WARN", $"خطا در پایش {group.Key.FromCode}→{group.Key.ToCode}: {errText}");
                    }

                    _lastCycleAt = now;
                    await _storage.SaveTrackingAsync(_items).ConfigureAwait(false);
                }
                finally
                {
                    _stateGate.Release();
                }
            }

            bool canAlert;
            await _stateGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (cycleError is null)
                {
                    _consecutiveErrors = 0;
                    _lastError = null;
                }
                else
                {
                    _consecutiveErrors++;
                    _lastError = cycleError;
                }
                if (cycleKind is not null)
                    _lastCycleKind = cycleKind;
                if (lastLatency > 0)
                    _lastLatencyMs = lastLatency;

                canAlert = !_isGlobalPaused && alertsToDispatch.Count > 0;
            }
            finally
            {
                _stateGate.Release();
            }

            if (canAlert)
            {
                _storage.AppendLog("ALERT",
                    $"ظرفیت آزاد شد! ({string.Join("، ", alertsToDispatch.Select(a => $"قطار {a.TrainNumber}: {a.LastCounting} صندلی"))})");
                await _alerts.DispatchAvailableAsync(alertsToDispatch, settings, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Global pause interrupted the active cycle cleanly.
        }
        finally
        {
            await _stateGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                _isPollingNow = false;
            }
            finally
            {
                _stateGate.Release();
            }
            NotifyTrackingChanged();
            NotifyStatusChanged();
        }
    }

    private static TrainOption? FindTrainMatch(
        Dictionary<string, TrainOption> byKey,
        IReadOnlyList<TrainOption> trains,
        TrackedTrainItem live)
    {
        if (byKey.TryGetValue(live.TrainKey, out var exact))
            return exact;

        var fallback = trains
            .Where(t => string.Equals(t.TrainNumber, live.TrainNumber, StringComparison.Ordinal) &&
                        string.Equals(t.WagonType, live.WagonType, StringComparison.Ordinal))
            .OrderByDescending(t => t.Counting)
            .FirstOrDefault();

        return fallback;
    }

    private bool IsGlobalPausedFast()
    {
        _stateGate.Wait();
        try { return _isGlobalPaused; }
        finally { _stateGate.Release(); }
    }

    private async Task RunBackgroundLoopAsync(CancellationToken ct)
    {
        var settings = GetSettingsSnapshot();
        var activeCount = GetTrackingSnapshot().Count(x => !x.IsPaused && x.Status != TrackedStatus.Expired);
        if (activeCount > 0)
            await _alerts.DispatchStartedAsync(activeCount, settings, ct).ConfigureAwait(false);

        var rng = new Random();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunSingleCycleAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                await _stateGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                try
                {
                    _consecutiveErrors++;
                    _lastError = ex.Message;
                }
                finally
                {
                    _stateGate.Release();
                }
                _storage.AppendLog("ERROR", $"خطای پیش‌بینی‌نشده در حلقه پایش: {ex.Message}");
                NotifyStatusChanged();
            }

            var status = GetStatusSnapshot();
            var baseSeconds = Math.Max(5, GetSettingsSnapshot().PollSeconds);
            double sleepSec;

            if (_lastCycleKind == SearchResultKind.RateLimit && _consecutiveErrors > 0)
            {
                sleepSec = Math.Clamp(_consecutiveErrors * 45, 60, 180);
            }
            else if (_consecutiveErrors > 0)
            {
                sleepSec = Math.Min(_consecutiveErrors, 5) * 15;
            }
            else
            {
                var cycleTarget = Math.Max(baseSeconds, status.EffectiveCycleSeconds);
                var jitterFactor = 1.0 + (rng.NextDouble() * 0.30 - 0.15);
                sleepSec = Math.Max(4.0, cycleTarget * jitterFactor);
            }

            await _stateGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                _nextCheckAt = status.IsGlobalPaused || status.ActiveTrackedCount == 0
                    ? null
                    : _nowProvider().AddSeconds(sleepSec);
            }
            finally
            {
                _stateGate.Release();
            }
            NotifyStatusChanged();

            await _delayAsync(TimeSpan.FromSeconds(sleepSec), ct).ConfigureAwait(false);
        }
    }

    private WatcherStatusSnapshot BuildStatusSnapshotLocked()
    {
        var active = _items.Where(x => !x.IsPaused && x.Status != TrackedStatus.Expired).ToList();
        var groupCount = active
            .Select(x => (x.FromCode, x.ToCode, x.GoDate, x.Passengers, x.TicketType))
            .Distinct()
            .Count();
        var effectiveCycle = groupCount == 0
            ? _settings.PollSeconds
            : Math.Max(_settings.PollSeconds, groupCount * (int)MinInterRequestGap.TotalSeconds);

        return new WatcherStatusSnapshot(
            _isGlobalPaused,
            _isPollingNow,
            _alerts.IsAlarmActive,
            active.Count,
            _items.Count,
            groupCount,
            effectiveCycle,
            _lastCycleAt,
            _lastError,
            _lastLatencyMs,
            _totalChecks,
            _nextCheckAt,
            _lastCycleKind);
    }

    private void NotifyTrackingChanged() => TrackingListChanged?.Invoke(GetTrackingSnapshot());
    private void NotifyStatusChanged() => StatusChanged?.Invoke(GetStatusSnapshot());

    private static TrackedTrainItem CloneItem(TrackedTrainItem x) => new()
    {
        Id = x.Id,
        FromCode = x.FromCode,
        FromName = x.FromName,
        ToCode = x.ToCode,
        ToName = x.ToName,
        GoDate = x.GoDate,
        Passengers = x.Passengers,
        TicketType = x.TicketType,
        TrainKey = x.TrainKey,
        TrainNumber = x.TrainNumber,
        ExitTime = x.ExitTime,
        ArrivalTime = x.ArrivalTime,
        WagonType = x.WagonType,
        WagonName = x.WagonName,
        WagonInfo = x.WagonInfo,
        CompanyName = x.CompanyName,
        MinSeats = x.MinSeats,
        IsPaused = x.IsPaused,
        Status = x.Status,
        LastCounting = x.LastCounting,
        PreviousCounting = x.PreviousCounting,
        ConsecutiveErrors = x.ConsecutiveErrors,
        PendingConfirmHits = x.PendingConfirmHits,
        CheckCount = x.CheckCount,
        LastLatencyMs = x.LastLatencyMs,
        LastCostDisplay = x.LastCostDisplay,
        LastError = x.LastError,
        LastCheckedAt = x.LastCheckedAt,
        LastAvailableAt = x.LastAvailableAt,
        LastAlertAt = x.LastAlertAt,
        CreatedAt = x.CreatedAt
    };

    private static AppSettings CloneSettings(AppSettings s) => new()
    {
        PollSeconds = s.PollSeconds,
        AlertRepeatMinutes = s.AlertRepeatMinutes,
        ConfirmBeforeAlert = s.ConfirmBeforeAlert,
        TelegramBotToken = s.TelegramBotToken,
        TelegramChatId = s.TelegramChatId,
        TelegramApiBaseUrl = s.TelegramApiBaseUrl,
        TelegramProxyUrl = s.TelegramProxyUrl,
        RajaProxyUrl = s.RajaProxyUrl,
        OpenBrowserOnAlert = s.OpenBrowserOnAlert,
        SoundAlertEnabled = s.SoundAlertEnabled,
        StartMinimized = s.StartMinimized,
        AutoStartWindows = s.AutoStartWindows,
        Theme = s.Theme
    };
}
