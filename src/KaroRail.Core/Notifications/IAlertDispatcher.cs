using KaroRail.Core.Models;

namespace KaroRail.Core.Notifications;

public interface IAlertDispatcher
{
    bool IsAlarmActive { get; }
    event Action<bool>? AlarmStateChanged;
    Task DispatchAvailableAsync(IReadOnlyList<TrackedTrainItem> availableItems, AppSettings settings, CancellationToken ct = default);
    Task DispatchStartedAsync(int activeCount, AppSettings settings, CancellationToken ct = default);
    Task DispatchStoppedAsync(string reason, AppSettings settings, CancellationToken ct = default);
    void SilenceAlarm();
}
