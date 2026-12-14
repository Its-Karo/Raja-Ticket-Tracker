using System.Net;
using System.Text;
using KaroRail.Core.Dates;
using KaroRail.Core.Models;

namespace KaroRail.Core.Notifications;

public interface ITelegramNotifier
{
    Task<(bool Ok, string? Error)> SendMessageAsync(AppSettings settings, string text, CancellationToken ct = default);
    Task<(bool Ok, string? Error)> SendTestMessageAsync(AppSettings settings, CancellationToken ct = default);
    Task<(bool Ok, string? Error)> SendAvailabilityAlertAsync(AppSettings settings, IReadOnlyList<TrackedTrainItem> items, CancellationToken ct = default);
}

public sealed class TelegramNotifier : ITelegramNotifier, IDisposable
{
    private readonly Func<string?, HttpClient>? _clientFactory;
    private readonly object _lock = new();
    private string? _proxyUrl;
    private HttpClient _client;

    public TelegramNotifier(Func<string?, HttpClient>? clientFactory = null)
    {
        _clientFactory = clientFactory;
        _client = CreateClient(null);
    }

    public async Task<(bool Ok, string? Error)> SendMessageAsync(
        AppSettings settings,
        string text,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.TelegramBotToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
            return (false, "توکن ربات یا Chat ID تلگرام تنظیم نشده است.");

        var baseUrl = string.IsNullOrWhiteSpace(settings.TelegramApiBaseUrl)
            ? AppSettings.DefaultTelegramApiUrl
            : settings.TelegramApiBaseUrl.Trim().TrimEnd('/');

        var url = $"{baseUrl}/bot{settings.TelegramBotToken.Trim()}/sendMessage";
        var client = GetOrUpdateClient(settings.TelegramProxyUrl);

        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["chat_id"] = settings.TelegramChatId.Trim(),
                ["text"] = text,
                ["disable_web_page_preview"] = "true"
            });

            using var res = await client.PostAsync(url, content, ct).ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
                return (true, null);

            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return (false, $"HTTP {(int)res.StatusCode}: {body}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public Task<(bool Ok, string? Error)> SendTestMessageAsync(AppSettings settings, CancellationToken ct = default)
    {
        var msg = $"✅ اتصال {KaroRailInfo.Name} ({KaroRailInfo.Subtitle}) به تلگرام برقرار است!\n" +
                  $"زمان تست: {DateTime.Now:HH:mm:ss}";
        return SendMessageAsync(settings, msg, ct);
    }

    public Task<(bool Ok, string? Error)> SendAvailabilityAlertAsync(
        AppSettings settings,
        IReadOnlyList<TrackedTrainItem> items,
        CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"🚨 ظرفیت بلیط قطار آزاد شد! ({KaroRailInfo.Name})");
        sb.AppendLine();

        foreach (var item in items.Take(6))
        {
            var displayDate = JalaliDateService.ToDisplayDate(item.GoDate);
            var url = RajaUrlBuilder.BuildSearchUrl(
                item.FromCode, item.ToCode, item.GoDate, item.Passengers, item.TicketType);
            sb.AppendLine($"🚆 قطار {item.TrainNumber} — {item.FromName} ← {item.ToName}");
            sb.AppendLine($"📅 تاریخ: {displayDate} | ساعت: {item.ExitTime}");
            sb.AppendLine($"🎫 {item.WagonName} ({item.WagonInfo})");
            sb.AppendLine($"💺 ظرفیت: {item.LastCounting} صندلی" +
                          (string.IsNullOrWhiteSpace(item.LastCostDisplay) ? "" : $" | {item.LastCostDisplay} ریال"));
            sb.AppendLine($"🔗 خرید سریع: {url}");
            sb.AppendLine();
        }

        return SendMessageAsync(settings, sb.ToString().TrimEnd(), ct);
    }

    private HttpClient GetOrUpdateClient(string? telegramProxyUrl)
    {
        var norm = string.IsNullOrWhiteSpace(telegramProxyUrl) ? null : telegramProxyUrl.Trim();
        lock (_lock)
        {
            if (string.Equals(_proxyUrl, norm, StringComparison.Ordinal))
                return _client;

            _proxyUrl = norm;
            _client = CreateClient(norm);
            return _client;
        }
    }

    private HttpClient CreateClient(string? proxyUrl)
    {
        if (_clientFactory is not null)
            return _clientFactory(proxyUrl);

        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        if (!string.IsNullOrWhiteSpace(proxyUrl) && Uri.TryCreate(proxyUrl, UriKind.Absolute, out var uri))
        {
            handler.Proxy = new WebProxy(uri);
            handler.UseProxy = true;
        }
        else
        {
            handler.UseProxy = false;
        }

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"{KaroRailInfo.Name}/{KaroRailInfo.Version}");
        return client;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _client.Dispose();
        }
    }
}
