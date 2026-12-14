using System.Text.Json;
using System.Text.Json.Serialization;
using KaroRail.Core.Models;

namespace KaroRail.Core.Storage;

public interface IAppStorage
{
    string DataDirectory { get; }
    Task<AppSettings> LoadSettingsAsync();
    Task SaveSettingsAsync(AppSettings settings);
    Task<IReadOnlyList<TrackedTrainItem>> LoadTrackingAsync();
    Task SaveTrackingAsync(IReadOnlyList<TrackedTrainItem> items);
    IReadOnlyList<LogEntry> GetRecentLogs(int limit = 100);
    void AppendLog(string level, string message);
    event Action<LogEntry>? LogAdded;
}

public sealed class JsonAppStorage : IAppStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;
    private readonly string _trackingPath;
    private readonly string _logPath;
    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private readonly object _logLock = new();
    private readonly Queue<LogEntry> _recentLogs = new();
    private const int MaxInMemoryLogs = 250;
    private const long MaxLogFileBytes = 5 * 1024 * 1024;

    public JsonAppStorage(string? dataDirectory = null)
    {
        DataDirectory = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KaroRail");
        Directory.CreateDirectory(DataDirectory);
        _settingsPath = Path.Combine(DataDirectory, "settings.json");
        _trackingPath = Path.Combine(DataDirectory, "tracking.json");
        var logsDir = Path.Combine(DataDirectory, "logs");
        Directory.CreateDirectory(logsDir);
        _logPath = Path.Combine(logsDir, "karorail.log");
    }

    public string DataDirectory { get; }
    public event Action<LogEntry>? LogAdded;

    public async Task<AppSettings> LoadSettingsAsync()
    {
        await _ioGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            var json = await File.ReadAllTextAsync(_settingsPath).ConfigureAwait(false);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            NormalizeSettings(settings);
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        NormalizeSettings(settings);
        await _ioGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await WriteAtomicAsync(_settingsPath, settings).ConfigureAwait(false);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task<IReadOnlyList<TrackedTrainItem>> LoadTrackingAsync()
    {
        await _ioGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(_trackingPath))
                return [];

            var json = await File.ReadAllTextAsync(_trackingPath).ConfigureAwait(false);
            return JsonSerializer.Deserialize<List<TrackedTrainItem>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task SaveTrackingAsync(IReadOnlyList<TrackedTrainItem> items)
    {
        await _ioGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await WriteAtomicAsync(_trackingPath, items).ConfigureAwait(false);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public IReadOnlyList<LogEntry> GetRecentLogs(int limit = 100)
    {
        lock (_logLock)
        {
            return _recentLogs.TakeLast(Math.Clamp(limit, 1, MaxInMemoryLogs)).Reverse().ToList();
        }
    }

    public void AppendLog(string level, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, level, message);
        lock (_logLock)
        {
            _recentLogs.Enqueue(entry);
            while (_recentLogs.Count > MaxInMemoryLogs)
                _recentLogs.Dequeue();

            try
            {
                if (File.Exists(_logPath) && new FileInfo(_logPath).Length > MaxLogFileBytes)
                    File.Delete(_logPath);
                var line = $"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(_logPath, line);
            }
            catch
            {
                // Log file IO failures should never disrupt polling.
            }
        }
        LogAdded?.Invoke(entry);
    }

    public static void NormalizeSettings(AppSettings s)
    {
        s.PollSeconds = Math.Clamp(s.PollSeconds, 5, 3600);
        s.AlertRepeatMinutes = Math.Clamp(s.AlertRepeatMinutes, 1, 1440);
        s.TelegramBotToken = (s.TelegramBotToken ?? string.Empty).Trim();
        s.TelegramChatId = (s.TelegramChatId ?? string.Empty).Trim();
        s.TelegramApiBaseUrl = (s.TelegramApiBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        s.TelegramProxyUrl = (s.TelegramProxyUrl ?? string.Empty).Trim();
        s.RajaProxyUrl = (s.RajaProxyUrl ?? string.Empty).Trim();
        s.Theme = s.Theme is "light" or "dark" or "system" ? s.Theme : "system";
    }

    private static async Task WriteAtomicAsync<T>(string path, T payload)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await File.WriteAllTextAsync(tmp, json).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }
}
