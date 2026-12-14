using System.Diagnostics;
using System.Media;
using KaroRail.Core.Dates;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Storage;
using KaroRail.Web.Endpoints;

namespace KaroRail.Desktop;

public sealed class WindowsAlertDispatcher : IAlertDispatcher, ISoundTestableAlert, IDisposable
{
    private readonly ITelegramNotifier _telegram;
    private readonly IAppStorage _storage;
    private readonly byte[] _alarmWavBytes;
    private readonly object _soundLock = new();

    private SoundPlayer? _player;
    private MemoryStream? _wavStream;
    private System.Threading.Timer? _autoStopTimer;
    private volatile bool _isAlarmActive;

    public WindowsAlertDispatcher(ITelegramNotifier telegram, IAppStorage storage)
    {
        _telegram = telegram;
        _storage = storage;
        _alarmWavBytes = SynthesizeChimeWav();
    }

    public Action<string, string>? ShowBalloonCallback { get; set; }
    public event Action<bool>? AlarmStateChanged;

    public bool IsAlarmActive => _isAlarmActive;

    public async Task DispatchAvailableAsync(
        IReadOnlyList<TrackedTrainItem> availableItems,
        AppSettings settings,
        CancellationToken ct = default)
    {
        if (availableItems.Count == 0)
            return;

        if (settings.SoundAlertEnabled)
            StartLoopingAlarm(TimeSpan.FromSeconds(90));

        var first = availableItems[0];
        var summary = string.Join("\n", availableItems.Take(3).Select(t =>
            $"قطار {t.TrainNumber} ({t.ExitTime}) — {t.LastCounting} صندلی — {JalaliDateService.ToDisplayDate(t.GoDate)}"));
        ShowBalloonCallback?.Invoke($"{KaroRailInfo.Name} — ظرفیت بلیط آزاد شد!", summary);

        if (settings.OpenBrowserOnAlert)
        {
            try
            {
                var url = RajaUrlBuilder.BuildSearchUrl(
                    first.FromCode, first.ToCode, first.GoDate, first.Passengers, first.TicketType);
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _storage.AppendLog("WARN", $"باز کردن مرورگر ناموفق بود: {ex.Message}");
            }
        }

        var (ok, err) = await _telegram.SendAvailabilityAlertAsync(settings, availableItems, ct).ConfigureAwait(false);
        if (!ok && !string.IsNullOrWhiteSpace(err) && !string.IsNullOrWhiteSpace(settings.TelegramBotToken))
            _storage.AppendLog("WARN", $"ارسال پیام تلگرام ناموفق بود: {err}");
    }

    public async Task DispatchStartedAsync(int activeCount, AppSettings settings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.TelegramBotToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
            return;

        await _telegram.SendMessageAsync(
            settings,
            $"✅ {KaroRailInfo.Name} فعال شد ({activeCount} قطار در حال پایش).",
            ct).ConfigureAwait(false);
    }

    public async Task DispatchStoppedAsync(string reason, AppSettings settings, CancellationToken ct = default)
    {
        SilenceAlarm();
        if (string.IsNullOrWhiteSpace(settings.TelegramBotToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
            return;

        await _telegram.SendMessageAsync(
            settings,
            $"⏹ {KaroRailInfo.Name} متوقف شد ({reason}).",
            ct).ConfigureAwait(false);
    }

    public void SilenceAlarm()
    {
        bool wasActive;
        lock (_soundLock)
        {
            wasActive = _isAlarmActive;
            SilenceAlarmLocked();
        }
        if (wasActive)
            AlarmStateChanged?.Invoke(false);
    }

    public async Task PlayTestSoundAsync(CancellationToken ct = default)
    {
        StartLoopingAlarm(TimeSpan.FromSeconds(2));
        await Task.Delay(2100, ct).ConfigureAwait(false);
    }

    private void StartLoopingAlarm(TimeSpan duration)
    {
        lock (_soundLock)
        {
            SilenceAlarmLocked();
            _wavStream = new MemoryStream(_alarmWavBytes, writable: false);
            _player = new SoundPlayer(_wavStream);
            _player.PlayLooping();
            _isAlarmActive = true;
            _autoStopTimer = new System.Threading.Timer(_ => SilenceAlarm(), null, duration, Timeout.InfiniteTimeSpan);
        }
        AlarmStateChanged?.Invoke(true);
    }

    private void SilenceAlarmLocked()
    {
        _autoStopTimer?.Dispose();
        _autoStopTimer = null;
        try
        {
            _player?.Stop();
            _player?.Dispose();
        }
        catch { }
        _player = null;
        _wavStream?.Dispose();
        _wavStream = null;
        _isAlarmActive = false;
    }

    // Builds an in-memory 16-bit PCM WAV dual-tone chime (1568Hz -> 1046Hz -> 1568Hz).
    private static byte[] SynthesizeChimeWav()
    {
        const int sampleRate = 22050;
        var notes = new (double Freq, double Seconds)[]
        {
            (1568.0, 0.22),
            (0.0, 0.05),
            (1046.5, 0.22),
            (0.0, 0.05),
            (1568.0, 0.28),
            (0.0, 0.35)
        };

        var totalSamples = notes.Sum(n => (int)(n.Seconds * sampleRate));
        using var ms = new MemoryStream(44 + totalSamples * 2);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + totalSamples * 2);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(totalSamples * 2);

        foreach (var (freq, sec) in notes)
        {
            var count = (int)(sec * sampleRate);
            for (var i = 0; i < count; i++)
            {
                if (freq <= 0)
                {
                    bw.Write((short)0);
                    continue;
                }
                var env = Math.Min(1.0, Math.Min(i / 250.0, (count - i) / 250.0));
                var sample = Math.Sin(2.0 * Math.PI * freq * i / sampleRate) * 0.48 * env;
                bw.Write((short)(sample * short.MaxValue));
            }
        }

        bw.Flush();
        return ms.ToArray();
    }

    public void Dispose() => SilenceAlarm();
}
