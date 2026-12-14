using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using KaroRail.Core.Models;
using KaroRail.Core.Watcher;
using Microsoft.Extensions.DependencyInjection;

namespace KaroRail.Mobile.Platforms.Android;

[Service(
    Name = "ir.karorail.tracker.KaroWatcherService",
    ForegroundServiceType = ForegroundService.TypeSpecialUse,
    Exported = false)]
public sealed class KaroWatcherService : Service
{
    public const int NotificationId = 1001;
    public const string ExtraStatusText = "status_text";

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        AndroidAlertDispatcher.EnsureNotificationChannels();

        // StartForeground must execute immediately on the main thread without waiting on locks or IO.
        var text = intent?.GetStringExtra(ExtraStatusText);
        if (string.IsNullOrWhiteSpace(text))
            text = $"{KaroRailInfo.Name} در پس‌زمینه فعال است";

        var notification = BuildNotification(this, text);
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            StartForeground(NotificationId, notification, ForegroundService.TypeSpecialUse);
        else
            StartForeground(NotificationId, notification);

        _ = Task.Run(async () =>
        {
            var engine = IPlatformApplication.Current?.Services.GetService<WatcherEngine>();
            if (engine is null)
            {
                StopSelf(startId);
                return;
            }

            await engine.InitializeAsync().ConfigureAwait(false);
            var snap = engine.GetStatusSnapshot();
            if (!WatcherServicePolicy.ShouldRun(snap))
            {
                StopSelf(startId);
                return;
            }

            engine.StartBackgroundLoop();
            var freshText = $"در حال پایش {snap.ActiveTrackedCount} قطار (هر {snap.EffectiveCycleSeconds} ثانیه)";
            NotificationManagerCompat.From(this)?.Notify(NotificationId, BuildNotification(this, freshText));
        });

        return StartCommandResult.Sticky;
    }

    public override void OnTimeout(int startId)
    {
        StopSelf(startId);
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            base.OnTimeout(startId);
    }

    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        StopSelf(startId);
        if (OperatingSystem.IsAndroidVersionAtLeast(35))
            base.OnTimeout(startId, fgsType);
    }

    public static Notification BuildNotification(Context ctx, string text)
    {
        var openIntent = new Intent(ctx, typeof(MainActivity));
        openIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var openPi = PendingIntent.GetActivity(
            ctx, 10, openIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var pauseIntent = new Intent(ctx, typeof(AlarmActionReceiver));
        pauseIntent.SetAction(AlarmActionReceiver.ActionPauseWatcher);
        var pausePi = PendingIntent.GetBroadcast(
            ctx, 11, pauseIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        return new NotificationCompat.Builder(ctx, AndroidAlertDispatcher.StatusChannelId)!
            .SetSmallIcon(global::Android.Resource.Drawable.IcPopupSync)!
            .SetContentTitle($"{KaroRailInfo.Name} — {KaroRailInfo.Subtitle}")!
            .SetContentText(text)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetPriority((int)NotificationPriority.Low)!
            .SetContentIntent(openPi)!
            .AddAction(0, "مکث پایش", pausePi)!
            .Build()!;
    }
}
