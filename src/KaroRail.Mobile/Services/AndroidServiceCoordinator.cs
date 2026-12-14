using Android.Content;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using KaroRail.Core.Models;
using KaroRail.Core.Watcher;
using KaroRail.Mobile.Platforms.Android;
using Application = Android.App.Application;

namespace KaroRail.Mobile.Services;

public sealed class AndroidServiceCoordinator
{
    private readonly WatcherEngine _engine;
    private readonly object _lock = new();
    private bool _serviceRunning;
    private string? _lastNotificationText;

    public AndroidServiceCoordinator(WatcherEngine engine)
    {
        _engine = engine;
        _engine.StatusChanged += OnStatusChanged;
    }

    public void SyncNow() => OnStatusChanged(_engine.GetStatusSnapshot());

    private void OnStatusChanged(WatcherStatusSnapshot status)
    {
        var ctx = Application.Context;
        var text = $"در حال پایش {status.ActiveTrackedCount} قطار (هر {status.EffectiveCycleSeconds} ثانیه)";

        lock (_lock)
        {
            var action = WatcherServicePolicy.EvaluateTransition(_serviceRunning, status);

            switch (action)
            {
                case ServiceSyncAction.Start:
                    try
                    {
                        var intent = new Intent(ctx, typeof(KaroWatcherService));
                        intent.PutExtra(KaroWatcherService.ExtraStatusText, text);
                        ContextCompat.StartForegroundService(ctx, intent);
                        _serviceRunning = true;
                        _lastNotificationText = text;
                    }
                    catch
                    {
                        // Background FGS starts may be deferred; MainActivity.OnResume retries via SyncNow().
                    }
                    break;

                case ServiceSyncAction.UpdateNotification:
                    if (!string.Equals(_lastNotificationText, text, StringComparison.Ordinal))
                    {
                        try
                        {
                            NotificationManagerCompat.From(ctx)?.Notify(
                                KaroWatcherService.NotificationId,
                                KaroWatcherService.BuildNotification(ctx, text));
                            _lastNotificationText = text;
                        }
                        catch { }
                    }
                    break;

                case ServiceSyncAction.Stop:
                    try
                    {
                        ctx.StopService(new Intent(ctx, typeof(KaroWatcherService)));
                    }
                    catch { }
                    _serviceRunning = false;
                    _lastNotificationText = null;
                    break;
            }
        }
    }
}
