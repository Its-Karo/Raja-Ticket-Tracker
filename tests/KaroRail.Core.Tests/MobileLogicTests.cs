using KaroRail.Core.Models;
using KaroRail.Core.Storage;
using KaroRail.Core.Watcher;

namespace KaroRail.Core.Tests;

public class MobileLogicTests
{
    [Fact]
    public void SettingsPortability_ExportAndImport_RoundTripsAndClampsPollSeconds()
    {
        var original = new AppSettings
        {
            PollSeconds = 2,
            AlertRepeatMinutes = 15,
            ConfirmBeforeAlert = true,
            TelegramBotToken = "1234:TEST",
            TelegramChatId = "123456789",
            TelegramApiBaseUrl = "https://example-worker.workers.dev/",
            RajaProxyUrl = "http://127.0.0.1:10809",
            TelegramProxyUrl = "",
            OpenBrowserOnAlert = false,
            SoundAlertEnabled = true,
            Theme = "dark"
        };

        var json = SettingsPortability.ExportJson(original);
        var ok = SettingsPortability.TryImportJson(json, out var imported, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(imported);
        Assert.Equal(5, imported!.PollSeconds);
        Assert.True(imported.ConfirmBeforeAlert);
        Assert.Equal("1234:TEST", imported.TelegramBotToken);
        Assert.Equal("123456789", imported.TelegramChatId);
        Assert.Equal("https://example-worker.workers.dev", imported.TelegramApiBaseUrl);
        Assert.Equal("http://127.0.0.1:10809", imported.RajaProxyUrl);
        Assert.False(imported.OpenBrowserOnAlert);
        Assert.Equal("dark", imported.Theme);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not-json")]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    public void SettingsPortability_TryImportJson_RejectsInvalidInput(string badJson)
    {
        var ok = SettingsPortability.TryImportJson(badJson, out var settings, out var error);

        Assert.False(ok);
        Assert.Null(settings);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public async Task SettingsPortability_TryImportJson_AcceptsBomAndPreservesEmptyGateway()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-port-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new JsonAppStorage(dir);
            await storage.SaveSettingsAsync(new AppSettings
            {
                PollSeconds = 12,
                TelegramBotToken = "",
                TelegramChatId = "",
                TelegramApiBaseUrl = "",
                RajaProxyUrl = "http://127.0.0.1:10809",
                Theme = "dark"
            });

            var rawWithBom = "\uFEFF" + await File.ReadAllTextAsync(Path.Combine(dir, "settings.json"));
            var ok = SettingsPortability.TryImportJson(rawWithBom, out var imported, out var err);

            Assert.True(ok, err);
            Assert.NotNull(imported);
            Assert.Equal(12, imported!.PollSeconds);
            Assert.Equal(string.Empty, imported.TelegramApiBaseUrl);
            Assert.Equal("http://127.0.0.1:10809", imported.RajaProxyUrl);
            Assert.Equal("dark", imported.Theme);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 1, true)]
    [InlineData(false, 5, true)]
    public void WatcherServicePolicy_ShouldRun_EvaluatesActiveAndGlobalPause(
        bool isGlobalPaused, int activeCount, bool expected)
    {
        var snap = new WatcherStatusSnapshot(
            IsGlobalPaused: isGlobalPaused,
            IsPollingNow: false,
            IsAlarmActive: false,
            ActiveTrackedCount: activeCount,
            TotalTrackedCount: activeCount,
            ActiveGroupCount: activeCount > 0 ? 1 : 0,
            EffectiveCycleSeconds: 8,
            LastCycleAt: null,
            LastError: null);

        Assert.Equal(expected, WatcherServicePolicy.ShouldRun(snap));
    }

    [Theory]
    [InlineData(false, false, 0, ServiceSyncAction.Stop)]
    [InlineData(false, false, 2, ServiceSyncAction.Start)]
    [InlineData(true, false, 2, ServiceSyncAction.UpdateNotification)]
    [InlineData(true, true, 2, ServiceSyncAction.Stop)]
    [InlineData(true, false, 0, ServiceSyncAction.Stop)]
    public void WatcherServicePolicy_EvaluateTransition_HandlesStickyAndSteadyState(
        bool wasRunning, bool isGlobalPaused, int activeCount, ServiceSyncAction expected)
    {
        var snap = new WatcherStatusSnapshot(
            IsGlobalPaused: isGlobalPaused,
            IsPollingNow: false,
            IsAlarmActive: false,
            ActiveTrackedCount: activeCount,
            TotalTrackedCount: activeCount,
            ActiveGroupCount: activeCount > 0 ? 1 : 0,
            EffectiveCycleSeconds: 8,
            LastCycleAt: null,
            LastError: null);

        Assert.Equal(expected, WatcherServicePolicy.EvaluateTransition(wasRunning, snap));
    }
}
