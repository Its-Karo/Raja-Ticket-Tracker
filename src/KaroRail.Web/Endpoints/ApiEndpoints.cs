using System.Runtime.InteropServices;
using KaroRail.Core.Api;
using KaroRail.Core.Dates;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Stations;
using KaroRail.Core.Storage;
using KaroRail.Core.Watcher;
using KaroRail.Web.Hubs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace KaroRail.Web.Endpoints;

public static class ApiEndpoints
{
    public sealed record AddTrackingRequest(
        int FromCode,
        string FromName,
        int ToCode,
        string ToName,
        string GoDate,
        int Passengers,
        TicketType TicketType,
        TrainOption Train);

    public sealed record UpdateTrackingRequest(int? MinSeats);
    public sealed record ImportSettingsRequest(string Json);

    public sealed record EnrichedTrainOption(
        string TrainKey,
        string TrainNumber,
        string ExitTime,
        string ArrivalTime,
        string WagonType,
        string WagonName,
        string WagonInfo,
        string CompanyName,
        int Counting,
        string CostDisplay,
        string ShamsiDate,
        bool IsTracked,
        Guid? TrackedItemId,
        string BuyUrl);

    public sealed record EnrichedSearchResponse(
        SearchResultKind Kind,
        IReadOnlyList<EnrichedTrainOption> Trains,
        string? ErrorMessage,
        int? HttpStatus,
        string BuyUrl,
        long LatencyMs);

    public static void MapKaroRailApiEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/about", (IAppStorage storage) => Results.Ok(new
        {
            name = KaroRailInfo.Name,
            subtitle = KaroRailInfo.Subtitle,
            persianTitle = KaroRailInfo.PersianTitle,
            version = KaroRailInfo.Version,
            developer = KaroRailInfo.Developer,
            repoUrl = KaroRailInfo.GitHubRepoUrl,
            license = KaroRailInfo.LicenseName,
            runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription,
            dataDirectory = storage.DataDirectory
        }));

        api.MapGet("/stations", (IStationRepository repo, string? q, int? limit) =>
            Results.Ok(repo.Search(q, limit ?? 30)));

        api.MapPost("/stations/refresh", async (IRajaApiClient client, IStationRepository repo, CancellationToken ct) =>
        {
            var fresh = await client.FetchLatestStationsAsync(ct).ConfigureAwait(false);
            if (fresh is null || fresh.Count == 0)
                return Results.BadRequest(new { error = "دریافت لیست ایستگاه‌ها از سایت رجا ناموفق بود." });
            repo.UpdateStations(fresh);
            return Results.Ok(new { count = fresh.Count });
        });

        api.MapGet("/calendar/quick", (JalaliDateService jalali) =>
            Results.Ok(jalali.GetQuickDates()));

        api.MapGet("/calendar/month", (JalaliDateService jalali, int? year, int? month) =>
        {
            var (curY, curM) = jalali.GetCurrentYearMonth();
            var y = year ?? curY;
            var m = Math.Clamp(month ?? curM, 1, 12);
            return Results.Ok(jalali.GetMonthView(y, m));
        });

        api.MapPost("/search", async (
            [FromBody] TrainSearchQuery query,
            IRajaApiClient client,
            WatcherEngine engine,
            IAppStorage storage,
            CancellationToken ct) =>
        {
            var normDate = JalaliDateService.NormalizeGoDate(query.GoDate);
            if (query.FromCode <= 0 || query.ToCode <= 0 || normDate.Length != 8)
                return Results.BadRequest(new { error = "مبدا، مقصد و تاریخ شمسی معتبر نیستند." });

            var cleanQuery = query with
            {
                GoDate = normDate,
                Passengers = Math.Clamp(query.Passengers, 1, 6)
            };

            var res = await client.SearchTrainsAsync(cleanQuery, ct).ConfigureAwait(false);
            var tracked = engine.GetTrackingSnapshot()
                .Where(t => t.FromCode == cleanQuery.FromCode &&
                            t.ToCode == cleanQuery.ToCode &&
                            t.GoDate == cleanQuery.GoDate &&
                            t.Passengers == cleanQuery.Passengers &&
                            t.TicketType == cleanQuery.TicketType)
                .ToDictionary(t => t.TrainKey, t => t.Id, StringComparer.Ordinal);

            var buyUrl = RajaUrlBuilder.BuildSearchUrl(
                cleanQuery.FromCode, cleanQuery.ToCode, cleanQuery.GoDate, cleanQuery.Passengers, cleanQuery.TicketType);

            var enriched = res.Trains.Select(t =>
            {
                var isTracked = tracked.TryGetValue(t.TrainKey, out var trackedId);
                return new EnrichedTrainOption(
                    t.TrainKey,
                    t.TrainNumber,
                    t.ExitTime,
                    t.ArrivalTime,
                    t.WagonType,
                    t.WagonName,
                    t.WagonInfo,
                    t.CompanyName,
                    t.Counting,
                    t.CostDisplay,
                    t.ShamsiDate,
                    isTracked,
                    isTracked ? trackedId : null,
                    buyUrl);
            }).ToList();

            if (res.Kind is not SearchResultKind.Ok and not SearchResultKind.Empty)
                storage.AppendLog("WARN", $"جستجوی {cleanQuery.FromCode}→{cleanQuery.ToCode}: {res.ErrorMessage}");

            return Results.Ok(new EnrichedSearchResponse(res.Kind, enriched, res.ErrorMessage, res.HttpStatus, buyUrl, res.LatencyMs));
        });

        api.MapGet("/tracking", (WatcherEngine engine) =>
            Results.Ok(engine.GetTrackingSnapshot()));

        api.MapPost("/tracking", async (
            [FromBody] AddTrackingRequest req,
            WatcherEngine engine,
            IStationRepository stations,
            CancellationToken ct) =>
        {
            var normDate = JalaliDateService.NormalizeGoDate(req.GoDate);
            if (req.FromCode <= 0 || req.ToCode <= 0 || normDate.Length != 8 || req.Train is null)
                return Results.BadRequest(new { error = "اطلاعات قطار برای یادآوری ناقص است." });

            var fromName = string.IsNullOrWhiteSpace(req.FromName)
                ? (stations.FindByCode(req.FromCode)?.Name ?? req.FromCode.ToString())
                : req.FromName;
            var toName = string.IsNullOrWhiteSpace(req.ToName)
                ? (stations.FindByCode(req.ToCode)?.Name ?? req.ToCode.ToString())
                : req.ToName;

            var query = new TrainSearchQuery(
                req.FromCode,
                req.ToCode,
                normDate,
                Math.Clamp(req.Passengers, 1, 6),
                req.TicketType);

            var added = await engine.AddTrackedTrainAsync(query, fromName, toName, req.Train, ct).ConfigureAwait(false);
            return Results.Ok(added);
        });

        api.MapPatch("/tracking/{id:guid}", async (
            Guid id,
            [FromBody] UpdateTrackingRequest req,
            WatcherEngine engine,
            CancellationToken ct) =>
        {
            if (req.MinSeats is null or < 1 or > 20)
                return Results.BadRequest(new { error = "حداقل صندلی باید بین ۱ تا ۲۰ باشد." });

            var updated = await engine.UpdateMinSeatsAsync(id, req.MinSeats.Value, ct).ConfigureAwait(false);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        api.MapPatch("/tracking/{id:guid}/pause", async (Guid id, WatcherEngine engine, CancellationToken ct) =>
        {
            var updated = await engine.SetPausedAsync(id, true, ct).ConfigureAwait(false);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        api.MapPatch("/tracking/{id:guid}/resume", async (Guid id, WatcherEngine engine, CancellationToken ct) =>
        {
            var updated = await engine.SetPausedAsync(id, false, ct).ConfigureAwait(false);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        api.MapDelete("/tracking/{id:guid}", async (Guid id, WatcherEngine engine, CancellationToken ct) =>
        {
            var removed = await engine.RemoveTrackedTrainAsync(id, ct).ConfigureAwait(false);
            return removed ? Results.NoContent() : Results.NotFound();
        });

        api.MapDelete("/tracking", async (WatcherEngine engine, CancellationToken ct) =>
        {
            await engine.ClearAllAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        api.MapPost("/tracking/pause-all", async (WatcherEngine engine, CancellationToken ct) =>
        {
            await engine.SetAllPausedAsync(true, ct).ConfigureAwait(false);
            return Results.Ok(engine.GetTrackingSnapshot());
        });

        api.MapPost("/tracking/resume-all", async (WatcherEngine engine, CancellationToken ct) =>
        {
            await engine.SetAllPausedAsync(false, ct).ConfigureAwait(false);
            return Results.Ok(engine.GetTrackingSnapshot());
        });

        api.MapGet("/state", (WatcherEngine engine) =>
            Results.Ok(engine.GetStatusSnapshot()));

        api.MapPost("/watcher/poll-now", async (WatcherEngine engine, CancellationToken ct) =>
        {
            await engine.RunSingleCycleAsync(ct).ConfigureAwait(false);
            return Results.Ok(engine.GetStatusSnapshot());
        });

        api.MapPost("/watcher/pause", async (WatcherEngine engine, CancellationToken ct) =>
        {
            await engine.SetGlobalPausedAsync(true, ct).ConfigureAwait(false);
            return Results.Ok(engine.GetStatusSnapshot());
        });

        api.MapPost("/watcher/resume", async (WatcherEngine engine, CancellationToken ct) =>
        {
            await engine.SetGlobalPausedAsync(false, ct).ConfigureAwait(false);
            return Results.Ok(engine.GetStatusSnapshot());
        });

        api.MapPost("/alerts/silence", async (IAlertDispatcher alerts, WatcherEngine engine, IHubContext<WatcherHub> hub) =>
        {
            alerts.SilenceAlarm();
            var snapshot = engine.GetStatusSnapshot();
            await hub.Clients.All.SendAsync("WatcherStateChanged", snapshot).ConfigureAwait(false);
            return Results.Ok(snapshot);
        });

        api.MapGet("/settings", (WatcherEngine engine) =>
            Results.Ok(engine.GetSettingsSnapshot()));

        api.MapPut("/settings", async ([FromBody] AppSettings settings, WatcherEngine engine, CancellationToken ct) =>
        {
            if (settings.PollSeconds < 5)
                return Results.BadRequest(new { error = "فاصله بین بررسی‌ها نباید کمتر از ۵ ثانیه باشد (برای جلوگیری از محدودیت IP)." });
            if (settings.AlertRepeatMinutes < 1)
                return Results.BadRequest(new { error = "فاصله تکرار هشدار باید حداقل ۱ دقیقه باشد." });

            await engine.UpdateSettingsAsync(settings, ct).ConfigureAwait(false);
            return Results.Ok(engine.GetSettingsSnapshot());
        });

        api.MapGet("/settings/export", (WatcherEngine engine) =>
        {
            var json = SettingsPortability.ExportJson(engine.GetSettingsSnapshot());
            return Results.Text(json, "application/json; charset=utf-8");
        });

        api.MapPost("/settings/import", async ([FromBody] ImportSettingsRequest req, WatcherEngine engine, CancellationToken ct) =>
        {
            if (!SettingsPortability.TryImportJson(req.Json, out var parsed, out var err) || parsed is null)
                return Results.BadRequest(new { error = err ?? "فایل تنظیمات معتبر نیست." });

            await engine.UpdateSettingsAsync(parsed, ct).ConfigureAwait(false);
            return Results.Ok(engine.GetSettingsSnapshot());
        });

        api.MapPost("/settings/test-telegram", async (
            [FromBody] AppSettings? draft,
            WatcherEngine engine,
            ITelegramNotifier telegram,
            CancellationToken ct) =>
        {
            var settings = draft ?? engine.GetSettingsSnapshot();
            var (ok, error) = await telegram.SendTestMessageAsync(settings, ct).ConfigureAwait(false);
            return ok
                ? Results.Ok(new { ok = true, message = "پیام آزمایشی به تلگرام ارسال شد." })
                : Results.BadRequest(new { ok = false, error = error ?? "خطا در ارسال به تلگرام." });
        });

        api.MapPost("/settings/test-sound", async (
            IAlertDispatcher alerts,
            CancellationToken ct) =>
        {
            if (alerts is ISoundTestableAlert testable)
            {
                await testable.PlayTestSoundAsync(ct).ConfigureAwait(false);
                return Results.Ok(new { ok = true });
            }
            return Results.Ok(new { ok = false, message = "پخش صدای بومی در نسخه دسکتاپ ویندوز فعال است؛ در مرورگر از اعلان صوتی مرورگر استفاده می‌شود." });
        });

        api.MapGet("/logs", (IAppStorage storage, int? limit) =>
            Results.Ok(storage.GetRecentLogs(limit ?? 100)));
    }
}

public interface ISoundTestableAlert
{
    Task PlayTestSoundAsync(CancellationToken ct = default);
}
