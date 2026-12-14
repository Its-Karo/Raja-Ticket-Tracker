using Android.App;
using Android.Content;
using Android.Media;
using Android.OS;
using AndroidX.Core.App;
using KaroRail.Core.Dates;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Storage;
using KaroRail.Mobile.Services;
using Application = Android.App.Application;

namespace KaroRail.Mobile.Platforms.Android;

public sealed class AndroidAlertDispatcher : IAlertDispatcher, IDisposable
{
    public const string StatusChannelId = "karorail_watcher_status";
    public const string AlertChannelId = "karorail_ticket_alert";
    public const int AlertNotificationId = 2001;

    private readonly ITelegramNotifier _telegram;
    private readonly IAppStorage _storage;
    private readonly MobilePreferences _prefs;
    private readonly object _mediaLock = new();

    private MediaPlayer? _player;
    private System.Threading.Timer? _autoStopTimer;
    private volatile bool _isAlarmActive;
    private static volatile bool _isAppInForeground;
    private string? _cachedAlarmWavPath;

    public AndroidAlertDispatcher(
        ITelegramNotifier telegram,
        IAppStorage storage,
        MobilePreferences prefs)
    {
        _telegram = telegram;
        _storage = storage;
        _prefs = prefs;
        EnsureNotificationChannels();
    }

    public static bool IsAppInForeground
    {
        get => _isAppInForeground;
        set => _isAppInForeground = value;
    }

    public bool IsAlarmActive => _isAlarmActive;
    public event Action<bool>? AlarmStateChanged;

    public static void EnsureNotificationChannels()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var mgr = Application.Context.GetSystemService(Context.NotificationService) as NotificationManager;
        if (mgr is null)
            return;

        var statusChannel = new NotificationChannel(
            StatusChannelId,
            "وضعیت پایش پس‌زمینه",
            NotificationImportance.Low)
        {
            Description = $"نشان‌دهنده فعال بودن {KaroRailInfo.Name} در پس‌زمینه"
        };
        statusChannel.SetSound(null, null);
        statusChannel.EnableVibration(false);

        var alertChannel = new NotificationChannel(
            AlertChannelId,
            "هشدار آزاد شدن بلیط",
            NotificationImportance.High)
        {
            Description = "اعلان فوری هنگام باز شدن ظرفیت قطار"
        };
        // Silence notification channel sound because MediaPlayer manages USAGE_ALARM playback.
        alertChannel.SetSound(null, null);
        alertChannel.EnableVibration(false);
        alertChannel.LockscreenVisibility = NotificationVisibility.Public;

        mgr.CreateNotificationChannel(statusChannel);
        mgr.CreateNotificationChannel(alertChannel);
    }

    public async Task DispatchAvailableAsync(
        IReadOnlyList<TrackedTrainItem> availableItems,
        AppSettings settings,
        CancellationToken ct = default)
    {
        if (availableItems.Count == 0)
            return;

        if (settings.SoundAlertEnabled)
            StartLoopingAlarm(TimeSpan.FromSeconds(90), _prefs.BypassSilentMode);

        if (_prefs.VibrationEnabled)
            TriggerVibration();

        ShowHighPriorityNotification(availableItems);

        // Android blocks background browser launches; open only while the app is foregrounded.
        if (settings.OpenBrowserOnAlert && IsAppInForeground)
        {
            var first = availableItems[0];
            var url = RajaUrlBuilder.BuildSearchUrl(
                first.FromCode, first.ToCode, first.GoDate, first.Passengers, first.TicketType);
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (!IsAppInForeground) return;
                try
                {
                    await Launcher.Default.OpenAsync(url);
                }
                catch (Exception ex)
                {
                    _storage.AppendLog("WARN", $"باز کردن مرورگر ناموفق بود: {ex.Message}");
                }
            });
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
            $"✅ {KaroRailInfo.Name} (اندروید) فعال شد ({activeCount} قطار در حال پایش).",
            ct).ConfigureAwait(false);
    }

    public async Task DispatchStoppedAsync(string reason, AppSettings settings, CancellationToken ct = default)
    {
        SilenceAlarm();
        if (string.IsNullOrWhiteSpace(settings.TelegramBotToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
            return;

        await _telegram.SendMessageAsync(
            settings,
            $"⏹ {KaroRailInfo.Name} (اندروید) متوقف شد ({reason}).",
            ct).ConfigureAwait(false);
    }

    public void SilenceAlarm()
    {
        StopAudioAndVibration();
        var mgr = Application.Context.GetSystemService(Context.NotificationService) as NotificationManager;
        mgr?.Cancel(AlertNotificationId);
    }

    public async Task PlayTestSoundAsync(CancellationToken ct = default)
    {
        StartLoopingAlarm(TimeSpan.FromSeconds(2), _prefs.BypassSilentMode);
        if (_prefs.VibrationEnabled)
            TriggerVibration(singlePulse: true);
        await Task.Delay(2100, ct).ConfigureAwait(false);
    }

    private void StopAudioAndVibration()
    {
        bool wasActive;
        lock (_mediaLock)
        {
            wasActive = _isAlarmActive;
            StopAlarmLocked();
        }
        CancelVibration();

        if (wasActive)
            AlarmStateChanged?.Invoke(false);
    }

    private void StartLoopingAlarm(TimeSpan duration, bool bypassSilent)
    {
        lock (_mediaLock)
        {
            StopAlarmLocked();
            MediaPlayer? player = null;
            try
            {
                var wavPath = EnsureAlarmWavFile();
                player = new MediaPlayer();
                var attrs = new AudioAttributes.Builder()!
                    .SetUsage(bypassSilent ? AudioUsageKind.Alarm : AudioUsageKind.Notification)!
                    .SetContentType(AudioContentType.Sonification)!
                    .Build()!;
                player.SetAudioAttributes(attrs);
                player.SetDataSource(wavPath);
                player.Looping = true;
                player.Prepare();
                player.Start();
                _player = player;
                player = null;
                _isAlarmActive = true;
                _autoStopTimer = new System.Threading.Timer(_ => StopAudioAndVibration(), null, duration, Timeout.InfiniteTimeSpan);
            }
            catch (Exception ex)
            {
                try { player?.Release(); player?.Dispose(); } catch { }
                _storage.AppendLog("WARN", $"پخش آژیر صوتی ناموفق بود: {ex.Message}");
                _isAlarmActive = false;
            }
        }
        AlarmStateChanged?.Invoke(_isAlarmActive);
    }

    private void StopAlarmLocked()
    {
        _autoStopTimer?.Dispose();
        _autoStopTimer = null;
        try
        {
            if (_player is not null)
            {
                if (_player.IsPlaying)
                    _player.Stop();
                _player.Release();
                _player.Dispose();
            }
        }
        catch { }
        _player = null;
        _isAlarmActive = false;
    }

    private void ShowHighPriorityNotification(IReadOnlyList<TrackedTrainItem> items)
    {
        EnsureNotificationChannels();
        var ctx = Application.Context;
        var first = items[0];
        var buyUrl = RajaUrlBuilder.BuildSearchUrl(
            first.FromCode, first.ToCode, first.GoDate, first.Passengers, first.TicketType);

        var openAppIntent = new Intent(ctx, typeof(MainActivity));
        openAppIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var openAppPi = PendingIntent.GetActivity(
            ctx, 100, openAppIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var buyIntent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(buyUrl));
        buyIntent.AddFlags(ActivityFlags.NewTask);
        var buyPi = PendingIntent.GetActivity(
            ctx, 101, buyIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var silenceIntent = new Intent(ctx, typeof(AlarmActionReceiver));
        silenceIntent.SetAction(AlarmActionReceiver.ActionSilenceAlarm);
        var silencePi = PendingIntent.GetBroadcast(
            ctx, 102, silenceIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var lines = items.Take(3).Select(t =>
            $"قطار {t.TrainNumber} ({t.ExitTime}) — {t.LastCounting} صندلی — {JalaliDateService.ToDisplayDate(t.GoDate)}");
        var body = string.Join("\n", lines);

        var builder = new NotificationCompat.Builder(ctx, AlertChannelId)!
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)!
            .SetContentTitle($"{KaroRailInfo.Name} — ظرفیت بلیط آزاد شد!")!
            .SetContentText(lines.First())!
            .SetStyle(new NotificationCompat.BigTextStyle()!.BigText(body))!
            .SetPriority((int)NotificationPriority.Max)!
            .SetCategory(NotificationCompat.CategoryAlarm)!
            .SetAutoCancel(true)!
            .SetContentIntent(openAppPi)!
            .AddAction(0, "خرید سریع در مرورگر", buyPi)!
            .AddAction(0, "قطع آژیر", silencePi)!;

        NotificationManagerCompat.From(ctx)?.Notify(AlertNotificationId, builder.Build());
    }

    private static void TriggerVibration(bool singlePulse = false)
    {
        try
        {
            var ctx = Application.Context;
            Vibrator? vibrator;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                var vm = ctx.GetSystemService(Context.VibratorManagerService) as VibratorManager;
                vibrator = vm?.DefaultVibrator;
            }
            else
            {
#pragma warning disable CA1422
                vibrator = ctx.GetSystemService(Context.VibratorService) as Vibrator;
#pragma warning restore CA1422
            }

            if (vibrator is null || !vibrator.HasVibrator)
                return;

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                if (singlePulse)
                {
                    vibrator.Vibrate(VibrationEffect.CreateOneShot(250, VibrationEffect.DefaultAmplitude));
                }
                else
                {
                    long[] timings = [0, 350, 200, 350, 200, 500];
                    vibrator.Vibrate(VibrationEffect.CreateWaveform(timings, -1));
                }
            }
        }
        catch { }
    }

    private static void CancelVibration()
    {
        try
        {
            var ctx = Application.Context;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                (ctx.GetSystemService(Context.VibratorManagerService) as VibratorManager)?.DefaultVibrator.Cancel();
            }
            else
            {
#pragma warning disable CA1422
                (ctx.GetSystemService(Context.VibratorService) as Vibrator)?.Cancel();
#pragma warning restore CA1422
            }
        }
        catch { }
    }

    private string EnsureAlarmWavFile()
    {
        if (_cachedAlarmWavPath is not null && File.Exists(_cachedAlarmWavPath))
            return _cachedAlarmWavPath;

        var path = Path.Combine(Application.Context.CacheDir!.AbsolutePath, "karorail_alarm.wav");
        if (!File.Exists(path))
            File.WriteAllBytes(path, SynthesizeChimeWav());
        _cachedAlarmWavPath = path;
        return path;
    }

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
                var sample = Math.Sin(2.0 * Math.PI * freq * i / sampleRate) * 0.55 * env;
                bw.Write((short)(sample * short.MaxValue));
            }
        }

        bw.Flush();
        return ms.ToArray();
    }

    public void Dispose() => SilenceAlarm();
}
