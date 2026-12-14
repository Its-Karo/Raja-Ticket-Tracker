using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KaroRail.Core.Api;

public interface IRajaCredentialsProvider
{
    Task<(string ApiKey, string Passphrase)> GetAsync(bool forceRefresh = false, CancellationToken ct = default);
    void Invalidate();
}

public sealed class RajaHttpClientAccessor : IDisposable
{
    private readonly Func<HttpClient>? _customFactory;
    private readonly object _lock = new();
    private string? _currentProxy;
    private HttpClient _client;

    public RajaHttpClientAccessor(Func<HttpClient>? customFactory = null)
    {
        _customFactory = customFactory;
        _client = CreateClient(null);
    }

    public HttpClient GetClient()
    {
        lock (_lock)
        {
            return _client;
        }
    }

    public void UpdateProxy(string? proxyUrl)
    {
        if (_customFactory is not null)
            return;

        var normalized = string.IsNullOrWhiteSpace(proxyUrl) ? null : proxyUrl.Trim();
        lock (_lock)
        {
            if (string.Equals(_currentProxy, normalized, StringComparison.Ordinal))
                return;

            _currentProxy = normalized;
            // Let in-flight requests finish on the previous HttpClient before GC reclaims it.
            _client = CreateClient(normalized);
        }
    }

    private HttpClient CreateClient(string? proxyUrl)
    {
        if (_customFactory is not null)
            return _customFactory();

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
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

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, */*");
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

public sealed partial class RajaCredentialsProvider : IRajaCredentialsProvider
{
    public const string SiteBase = "https://www.raja.ir";
    // Last-resort public Angular frontend key when bundle download is temporarily unavailable.
    private const string PublicBundleFallbackKey =
        "sDSLk2rGId8L0jUz7N2vQK02vkGPf3DgqB0Yi9oqgI9yH3xWqxewCFOxdCmpMjbOROGTPMg162oK40pvX1asop23b0m2MNIulmNUxjwS2Vuq4opmBS4kVuHJUdSf60bJ";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);

    private readonly RajaHttpClientAccessor _httpAccessor;
    private readonly string _cacheFilePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _apiKey;
    private string? _passphrase;
    private DateTimeOffset _fetchedAt;

    public RajaCredentialsProvider(RajaHttpClientAccessor httpAccessor, string? cacheFilePath = null)
    {
        _httpAccessor = httpAccessor;
        _cacheFilePath = cacheFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KaroRail",
            "creds-cache.json");
    }

    public bool UsingFallbackKey { get; private set; }

    public void Invalidate()
    {
        _apiKey = null;
        _passphrase = null;
        _fetchedAt = DateTimeOffset.MinValue;
        try
        {
            if (File.Exists(_cacheFilePath))
                File.Delete(_cacheFilePath);
        }
        catch
        {
            // Cache deletion errors are non-fatal.
        }
    }

    public async Task<(string ApiKey, string Passphrase)> GetAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _apiKey is not null && _passphrase is not null &&
            DateTimeOffset.UtcNow - _fetchedAt < CacheTtl)
        {
            return (_apiKey, _passphrase);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _apiKey is not null && _passphrase is not null &&
                DateTimeOffset.UtcNow - _fetchedAt < CacheTtl)
            {
                return (_apiKey, _passphrase);
            }

            if (!forceRefresh && TryLoadDiskCache(out var diskKey, out var diskPass, out var diskTime) &&
                DateTimeOffset.UtcNow - diskTime < CacheTtl)
            {
                _apiKey = diskKey;
                _passphrase = diskPass;
                _fetchedAt = diskTime;
                return (_apiKey, _passphrase);
            }

            await FetchFromSiteAsync(ct).ConfigureAwait(false);
            return (_apiKey!, _passphrase!);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task FetchFromSiteAsync(CancellationToken ct)
    {
        var client = _httpAccessor.GetClient();

        using var indexRes = await client.GetAsync($"{SiteBase}/", ct).ConfigureAwait(false);
        var indexBody = await indexRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (RajaApiClient.IsRateLimitBody(indexBody) || !indexBody.Contains("<app-root", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "سایت رجا صفحه اصلی را برنگرداند. اگر خارج از ایران هستید پروکسی رجا یا VPN ایران را بررسی کنید.");
        }

        var cleanIndex = HtmlCommentRegex().Replace(indexBody, string.Empty);
        var bundleMatch = BundleRegex().Match(cleanIndex);
        if (!bundleMatch.Success)
            throw new InvalidOperationException("باندل اصلی سایت رجا پیدا نشد (احتمالاً ساختار سایت تغییر کرده است).");

        string? scrapedKey = null;
        try
        {
            using var bundleRes = await client.GetAsync($"{SiteBase}/{bundleMatch.Value}", ct).ConfigureAwait(false);
            if (bundleRes.IsSuccessStatusCode)
            {
                var bundleBody = await bundleRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var keyMatch = ApiKeyRegex().Match(bundleBody);
                if (keyMatch.Success)
                    scrapedKey = keyMatch.Groups[1].Value;
            }
        }
        catch
        {
            // Fall back to public bundle key if the script fetch fails.
        }

        if (!string.IsNullOrWhiteSpace(scrapedKey))
        {
            _apiKey = scrapedKey;
            UsingFallbackKey = false;
        }
        else
        {
            _apiKey = PublicBundleFallbackKey;
            UsingFallbackKey = true;
        }

        using var xrsRes = await client.GetAsync($"{SiteBase}/assets/File/xrs.json", ct).ConfigureAwait(false);
        var xrsBody = (await xrsRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).TrimStart('\uFEFF');
        using var xrsDoc = JsonDocument.Parse(xrsBody);
        if (!xrsDoc.RootElement.TryGetProperty("Key", out var keyProp) || string.IsNullOrWhiteSpace(keyProp.GetString()))
            throw new InvalidOperationException("کلید رمزنگاری از فایل xrs.json دریافت نشد.");

        _passphrase = keyProp.GetString()!;
        _fetchedAt = UsingFallbackKey ? DateTimeOffset.MinValue : DateTimeOffset.UtcNow;
        if (!UsingFallbackKey)
            SaveDiskCache(_apiKey, _passphrase, _fetchedAt);
    }

    private bool TryLoadDiskCache(out string apiKey, out string passphrase, out DateTimeOffset fetchedAt)
    {
        apiKey = string.Empty;
        passphrase = string.Empty;
        fetchedAt = DateTimeOffset.MinValue;
        try
        {
            if (!File.Exists(_cacheFilePath))
                return false;
            var json = File.ReadAllText(_cacheFilePath);
            var dto = JsonSerializer.Deserialize<CredCacheDto>(json);
            if (dto is null || string.IsNullOrWhiteSpace(dto.ApiKey) || string.IsNullOrWhiteSpace(dto.Passphrase))
                return false;
            apiKey = dto.ApiKey;
            passphrase = dto.Passphrase;
            fetchedAt = dto.FetchedAt;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SaveDiskCache(string apiKey, string passphrase, DateTimeOffset fetchedAt)
    {
        try
        {
            var dir = Path.GetDirectoryName(_cacheFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            var tmp = _cacheFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new CredCacheDto(apiKey, passphrase, fetchedAt)));
            File.Move(tmp, _cacheFilePath, overwrite: true);
        }
        catch
        {
            // Disk cache write failures are non-fatal.
        }
    }

    private sealed record CredCacheDto(string ApiKey, string Passphrase, DateTimeOffset FetchedAt);

    [GeneratedRegex(@"<!--[\s\S]*?-->", RegexOptions.Compiled)]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"main-es2015\.[a-f0-9]+\.js", RegexOptions.Compiled)]
    private static partial Regex BundleRegex();

    [GeneratedRegex("""setHeaders\s*:\s*\{\s*["']api-key["']\s*:\s*["']([^"']+)["']""", RegexOptions.Compiled)]
    private static partial Regex ApiKeyRegex();
}
