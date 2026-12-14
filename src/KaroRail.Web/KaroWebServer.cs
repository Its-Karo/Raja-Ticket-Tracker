using System.Diagnostics;
using System.Text.Json.Serialization;
using KaroRail.Core.Api;
using KaroRail.Core.Dates;
using KaroRail.Core.Models;
using KaroRail.Core.Notifications;
using KaroRail.Core.Stations;
using KaroRail.Core.Storage;
using KaroRail.Core.Watcher;
using KaroRail.Web.Endpoints;
using KaroRail.Web.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.FileProviders;

namespace KaroRail.Web;

public static class KaroWebServer
{
    public static WebApplication CreateApplication(
        string[] args,
        Action<IServiceCollection>? configureOverrides = null,
        string? listenUrl = null)
    {
        var webRoot = ResolveWebRoot();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = webRoot
        });

        if (!string.IsNullOrWhiteSpace(listenUrl))
            builder.WebHost.UseUrls(listenUrl);

        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        builder.Services.AddSignalR().AddJsonProtocol(o =>
        {
            o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        builder.Services.AddSingleton<IAppStorage>(_ => new JsonAppStorage());
        builder.Services.AddSingleton<IStationRepository, StationRepository>();
        builder.Services.AddSingleton<JalaliDateService>();
        builder.Services.AddSingleton<RajaHttpClientAccessor>();
        builder.Services.AddSingleton<IRajaCredentialsProvider>(sp =>
        {
            var storage = sp.GetRequiredService<IAppStorage>();
            var cachePath = Path.Combine(storage.DataDirectory, "creds-cache.json");
            return new RajaCredentialsProvider(sp.GetRequiredService<RajaHttpClientAccessor>(), cachePath);
        });
        builder.Services.AddSingleton<IRajaApiClient, RajaApiClient>();
        builder.Services.AddSingleton<ITelegramNotifier, TelegramNotifier>();
        builder.Services.AddSingleton<IAlertDispatcher, HeadlessAlertDispatcher>();
        builder.Services.AddSingleton<WatcherEngine>();
        builder.Services.AddHostedService<WatcherHostedService>();

        configureOverrides?.Invoke(builder.Services);

        var app = builder.Build();

        var embeddedProvider = new EmbeddedWwwRootFileProvider(typeof(KaroWebServer).Assembly);
        IFileProvider staticProvider = Directory.Exists(webRoot)
            ? new CompositeFileProvider(new PhysicalFileProvider(webRoot), embeddedProvider)
            : embeddedProvider;

        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = staticProvider });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = staticProvider });

        app.MapHub<WatcherHub>("/hubs/watcher");
        app.MapKaroRailApiEndpoints();

        var engine = app.Services.GetRequiredService<WatcherEngine>();
        var storage = app.Services.GetRequiredService<IAppStorage>();
        var hub = app.Services.GetRequiredService<IHubContext<WatcherHub>>();

        engine.TrackingListChanged += items =>
            _ = hub.Clients.All.SendAsync("TrackingListUpdated", items);
        engine.StatusChanged += status =>
            _ = hub.Clients.All.SendAsync("WatcherStateChanged", status);
        storage.LogAdded += entry =>
            _ = hub.Clients.All.SendAsync("LogAdded", entry);

        return app;
    }

    public static bool TryOpenBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                // Skip launching browser on headless Linux servers without a desktop session.
                if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")) &&
                    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
                {
                    return false;
                }
                Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false });
                return true;
            }
            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false });
                return true;
            }
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed class WatcherHostedService(WatcherEngine engine) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await engine.InitializeAsync(cancellationToken).ConfigureAwait(false);
            engine.StartBackgroundLoop();
        }

        public Task StopAsync(CancellationToken cancellationToken)
            => engine.StopAsync("توقف سرویس");
    }

    private static string ResolveWebRoot()
    {
        var baseDirWww = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (Directory.Exists(baseDirWww))
            return baseDirWww;

        var cwdWww = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        return Directory.Exists(cwdWww) ? cwdWww : baseDirWww;
    }

    private sealed class HeadlessAlertDispatcher(
        ITelegramNotifier telegram,
        IAppStorage storage) : IAlertDispatcher
    {
        public bool IsAlarmActive { get; private set; }
        public event Action<bool>? AlarmStateChanged;

        public async Task DispatchAvailableAsync(IReadOnlyList<TrackedTrainItem> availableItems, AppSettings settings, CancellationToken ct = default)
        {
            if (availableItems.Count == 0)
                return;

            IsAlarmActive = true;
            AlarmStateChanged?.Invoke(true);

            if (settings.OpenBrowserOnAlert)
            {
                var first = availableItems[0];
                var url = RajaUrlBuilder.BuildSearchUrl(
                    first.FromCode, first.ToCode, first.GoDate, first.Passengers, first.TicketType);
                TryOpenBrowser(url);
            }

            var (ok, err) = await telegram.SendAvailabilityAlertAsync(settings, availableItems, ct).ConfigureAwait(false);
            if (!ok && !string.IsNullOrWhiteSpace(err) && !string.IsNullOrWhiteSpace(settings.TelegramBotToken))
                storage.AppendLog("WARN", $"ارسال پیام تلگرام ناموفق بود: {err}");
        }

        public async Task DispatchStartedAsync(int activeCount, AppSettings settings, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(settings.TelegramBotToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
                return;
            await telegram.SendMessageAsync(settings, $"✅ {KaroRailInfo.Name} فعال شد ({activeCount} قطار در حال پایش).", ct).ConfigureAwait(false);
        }

        public async Task DispatchStoppedAsync(string reason, AppSettings settings, CancellationToken ct = default)
        {
            SilenceAlarm();
            if (string.IsNullOrWhiteSpace(settings.TelegramBotToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
                return;
            await telegram.SendMessageAsync(settings, $"⏹ {KaroRailInfo.Name} متوقف شد ({reason}).", ct).ConfigureAwait(false);
        }

        public void SilenceAlarm()
        {
            var wasActive = IsAlarmActive;
            IsAlarmActive = false;
            if (wasActive)
                AlarmStateChanged?.Invoke(false);
        }
    }
}
