using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using KaroRail.Core.Crypto;
using KaroRail.Core.Models;

namespace KaroRail.Core.Api;

public interface IRajaApiClient
{
    Task<TrainSearchResult> SearchTrainsAsync(TrainSearchQuery query, CancellationToken ct = default);
    Task<IReadOnlyList<Station>?> FetchLatestStationsAsync(CancellationToken ct = default);
}

public sealed class RajaApiClient(
    RajaHttpClientAccessor httpAccessor,
    IRajaCredentialsProvider credentialsProvider) : IRajaApiClient
{
    public const string ApiBase = "https://hostservice.raja.ir";
    public const string SearchPath = "/Api/ServiceProvider/TrainListEq";

    private static readonly string[] RateLimitMarkers = ["تعداد درخواست", "بیش از تعداد مجاز"];
    private const string NoTrainsMarker = "قطار یافت نشد";

    public static bool IsRateLimitBody(string body)
        => RateLimitMarkers.Any(m => body.Contains(m, StringComparison.Ordinal));

    public static SearchResultKind ClassifyResponse(HttpStatusCode status, string body)
    {
        if (status == HttpStatusCode.TooManyRequests || IsRateLimitBody(body))
            return SearchResultKind.RateLimit;
        if (body.Contains("<app-root", StringComparison.OrdinalIgnoreCase))
            return SearchResultKind.Blocked;
        if (body.Contains(NoTrainsMarker, StringComparison.Ordinal))
            return SearchResultKind.Empty;
        if (status == HttpStatusCode.OK)
        {
            var trimmed = body.TrimStart();
            return trimmed.StartsWith('{') ? SearchResultKind.Ok : SearchResultKind.ApiError;
        }
        if (status == HttpStatusCode.Forbidden)
            return body.TrimStart().StartsWith('"') ? SearchResultKind.AuthExpired : SearchResultKind.RateLimit;
        return SearchResultKind.ApiError;
    }

    public static IReadOnlyList<TrainOption> ParseTrains(string jsonBody)
    {
        using var doc = JsonDocument.Parse(jsonBody);
        if (!doc.RootElement.TryGetProperty("GoTrains", out var goTrains) ||
            goTrains.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var best = new Dictionary<string, TrainOption>(StringComparer.Ordinal);
        foreach (var row in goTrains.EnumerateArray())
        {
            var trainNumber = GetString(row, "TrainNumber");
            var exitTime = GetString(row, "ExitTime");
            var arrivalTime = GetString(row, "TimeOfArrival");
            var wagonType = GetString(row, "WagonType");
            var wagonName = GetString(row, "WagonName");
            var wagonInfo = GetString(row, "WagonInfo");
            var companyName = GetString(row, "CompanyName");
            var costDisplay = GetString(row, "CostDisplay");
            var shamsiDate = GetString(row, "ShamsiDate");
            var counting = Math.Max(0, GetInt(row, "Counting"));

            var key = $"{trainNumber}|{exitTime}|{wagonType}";
            var option = new TrainOption(
                key,
                trainNumber,
                exitTime,
                arrivalTime,
                wagonType,
                wagonName,
                wagonInfo,
                companyName,
                counting,
                costDisplay,
                shamsiDate);

            // Raja may return multiple quota rows per train; keep the highest seat count.
            if (!best.TryGetValue(key, out var prev) || option.Counting > prev.Counting)
                best[key] = option;
        }

        return best.Values
            .OrderBy(t => t.ExitTime, StringComparer.Ordinal)
            .ThenBy(t => t.TrainNumber, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<TrainSearchResult> SearchTrainsAsync(TrainSearchQuery query, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (status, body) = await ExecuteSearchRequestAsync(query, forceRefreshCreds: false, ct).ConfigureAwait(false);
            var kind = ClassifyResponse(status, body);

            if (kind == SearchResultKind.AuthExpired)
            {
                credentialsProvider.Invalidate();
                (status, body) = await ExecuteSearchRequestAsync(query, forceRefreshCreds: true, ct).ConfigureAwait(false);
                kind = ClassifyResponse(status, body);
            }

            sw.Stop();
            var latency = sw.ElapsedMilliseconds;

            return kind switch
            {
                SearchResultKind.Empty => new TrainSearchResult(SearchResultKind.Empty, [], LatencyMs: latency),
                SearchResultKind.Ok => ParseOkResult(body, (int)status, latency),
                SearchResultKind.RateLimit => new TrainSearchResult(
                    SearchResultKind.RateLimit, [],
                    "سایت رجا محدودیت موقت درخواست نمایش داد. فاصله پایش به‌طور خودکار افزایش می‌یابد.", (int)status, latency),
                SearchResultKind.Blocked => new TrainSearchResult(
                    SearchResultKind.Blocked, [],
                    "رجا به این IP پاسخ نداد (احتمالاً IP غیرایرانی یا مسدود است؛ پروکسی رجا یا VPN را بررسی کنید).", (int)status, latency),
                _ => new TrainSearchResult(
                    kind, [],
                    $"پاسخ نامعتبر از سرور رجا (کد {(int)status}).", (int)status, latency)
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new TrainSearchResult(SearchResultKind.NetworkError, [], ex.Message, LatencyMs: sw.ElapsedMilliseconds);
        }
    }

    private static TrainSearchResult ParseOkResult(string body, int status, long latency)
    {
        try
        {
            return new TrainSearchResult(SearchResultKind.Ok, ParseTrains(body), HttpStatus: status, LatencyMs: latency);
        }
        catch (JsonException)
        {
            return new TrainSearchResult(SearchResultKind.ApiError, [], "ساختار JSON دریافتی از سرور رجا معتبر نبود.", status, latency);
        }
    }

    public async Task<IReadOnlyList<Station>?> FetchLatestStationsAsync(CancellationToken ct = default)
    {
        try
        {
            var client = httpAccessor.GetClient();
            using var res = await client.GetAsync($"{RajaCredentialsProvider.SiteBase}/assets/File/station.json", ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
                return null;
            var body = (await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).TrimStart('\uFEFF');
            if (IsRateLimitBody(body) || !body.TrimStart().StartsWith('['))
                return null;

            return JsonSerializer.Deserialize<List<Station>>(body, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch
        {
            return null;
        }
    }

    private async Task<(HttpStatusCode Status, string Body)> ExecuteSearchRequestAsync(
        TrainSearchQuery query,
        bool forceRefreshCreds,
        CancellationToken ct)
    {
        var (apiKey, passphrase) = await credentialsProvider.GetAsync(forceRefreshCreds, ct).ConfigureAwait(false);
        var q = RajaCrypto.EncryptQ(RajaCrypto.BuildPlaintext(query), passphrase);
        var url = $"{ApiBase}{SearchPath}?q={Uri.EscapeDataString(q)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("api-key", apiKey);
        req.Headers.TryAddWithoutValidation("Origin", RajaCredentialsProvider.SiteBase);
        req.Headers.TryAddWithoutValidation("Referer", RajaCredentialsProvider.SiteBase + "/");

        var client = httpAccessor.GetClient();
        using var res = await client.SendAsync(req, ct).ConfigureAwait(false);
        var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (res.StatusCode, body);
    }

    private static string GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind != JsonValueKind.Null
            ? v.ToString().Trim()
            : string.Empty;

    private static int GetInt(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v))
            return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d))
            return (int)d;
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse(v.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
            return (int)parsed;
        return 0;
    }
}
