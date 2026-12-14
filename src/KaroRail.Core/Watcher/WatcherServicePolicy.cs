using KaroRail.Core.Models;

namespace KaroRail.Core.Watcher;

public enum ServiceSyncAction
{
    None,
    Start,
    UpdateNotification,
    Stop
}

public static class WatcherServicePolicy
{
    public static bool ShouldRun(WatcherStatusSnapshot status)
        => !status.IsGlobalPaused && status.ActiveTrackedCount > 0;

    public static ServiceSyncAction EvaluateTransition(bool wasRunning, WatcherStatusSnapshot status)
    {
        var shouldRun = ShouldRun(status);
        if (!shouldRun)
            return ServiceSyncAction.Stop;

        return wasRunning ? ServiceSyncAction.UpdateNotification : ServiceSyncAction.Start;
    }
}
