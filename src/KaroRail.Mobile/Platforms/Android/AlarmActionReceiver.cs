using Android.App;
using Android.Content;
using KaroRail.Core.Notifications;
using KaroRail.Core.Watcher;
using Microsoft.Extensions.DependencyInjection;

namespace KaroRail.Mobile.Platforms.Android;

[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class AlarmActionReceiver : BroadcastReceiver
{
    public const string ActionSilenceAlarm = "ir.karorail.tracker.ACTION_SILENCE_ALARM";
    public const string ActionPauseWatcher = "ir.karorail.tracker.ACTION_PAUSE_WATCHER";

    public override void OnReceive(Context? context, Intent? intent)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services is null || intent?.Action is null)
            return;

        if (intent.Action == ActionSilenceAlarm)
        {
            services.GetService<IAlertDispatcher>()?.SilenceAlarm();
        }
        else if (intent.Action == ActionPauseWatcher)
        {
            var engine = services.GetService<WatcherEngine>();
            if (engine is not null)
                _ = engine.SetGlobalPausedAsync(true);
        }
    }
}
