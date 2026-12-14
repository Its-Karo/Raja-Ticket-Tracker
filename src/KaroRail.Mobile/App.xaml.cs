using KaroRail.Core.Models;
using KaroRail.Core.Watcher;
using KaroRail.Mobile.Services;

namespace KaroRail.Mobile;

public partial class App : Application
{
    public App(WatcherEngine engine, AndroidServiceCoordinator coordinator)
    {
        InitializeComponent();

        _ = Task.Run(async () =>
        {
            await engine.InitializeAsync().ConfigureAwait(false);
            engine.StartBackgroundLoop();
            coordinator.SyncNow();
        });
    }

    protected override Window CreateWindow(IActivationState? activationState)
        => new(new MainPage()) { Title = $"{KaroRailInfo.Name} — {KaroRailInfo.Subtitle}" };
}
