using KaroRail.Core.Api;
using KaroRail.Core.Dates;
using KaroRail.Core.Notifications;
using KaroRail.Core.Stations;
using KaroRail.Core.Storage;
using KaroRail.Core.Watcher;
using KaroRail.Mobile.Platforms.Android;
using KaroRail.Mobile.Services;
using Microsoft.Extensions.Logging;

namespace KaroRail.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();

        builder.Services.AddSingleton<IAppStorage>(_ => new JsonAppStorage(FileSystem.AppDataDirectory));
        builder.Services.AddSingleton<IStationRepository, StationRepository>();
        builder.Services.AddSingleton<JalaliDateService>();
        builder.Services.AddSingleton<RajaHttpClientAccessor>();
        builder.Services.AddSingleton<IRajaCredentialsProvider>(sp =>
        {
            var storage = sp.GetRequiredService<IAppStorage>();
            return new RajaCredentialsProvider(
                sp.GetRequiredService<RajaHttpClientAccessor>(),
                Path.Combine(storage.DataDirectory, "creds-cache.json"));
        });
        builder.Services.AddSingleton<IRajaApiClient, RajaApiClient>();
        builder.Services.AddSingleton<ITelegramNotifier, TelegramNotifier>();
        builder.Services.AddSingleton<MobilePreferences>();
        builder.Services.AddSingleton<AndroidAlertDispatcher>();
        builder.Services.AddSingleton<IAlertDispatcher>(sp => sp.GetRequiredService<AndroidAlertDispatcher>());
        builder.Services.AddSingleton<WatcherEngine>();
        builder.Services.AddSingleton<AndroidServiceCoordinator>();
        builder.Services.AddSingleton<AppThemeService>();
        builder.Services.AddSingleton<MobileSearchState>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
