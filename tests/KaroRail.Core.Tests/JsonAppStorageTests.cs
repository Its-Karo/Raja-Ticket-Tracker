using KaroRail.Core.Models;
using KaroRail.Core.Storage;

namespace KaroRail.Core.Tests;

public class JsonAppStorageTests
{
    [Fact]
    public async Task SaveAndLoadSettings_RoundTripsAndEnforcesMinimumPollSeconds()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-storage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new JsonAppStorage(dir);
            await storage.SaveSettingsAsync(new AppSettings
            {
                PollSeconds = 2,
                ConfirmBeforeAlert = true,
                TelegramBotToken = "123:abc",
                TelegramChatId = "999",
                RajaProxyUrl = "http://127.0.0.1:10809"
            });

            var loaded = await storage.LoadSettingsAsync();

            Assert.Equal(5, loaded.PollSeconds);
            Assert.True(loaded.ConfirmBeforeAlert);
            Assert.Equal("123:abc", loaded.TelegramBotToken);
            Assert.Equal("http://127.0.0.1:10809", loaded.RajaProxyUrl);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task SaveAndLoadTracking_RoundTripsTrackedItemsAtomically()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karorail-track-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new JsonAppStorage(dir);
            var item = new TrackedTrainItem
            {
                FromCode = 189,
                FromName = "مراغه",
                ToCode = 1,
                ToName = "تهران",
                GoDate = "14050615",
                Passengers = 2,
                MinSeats = 2,
                TrainKey = "242|18:30|101",
                TrainNumber = "242",
                ExitTime = "18:30",
                WagonName = "4 تخته نوین"
            };

            await storage.SaveTrackingAsync([item]);
            var loaded = await storage.LoadTrackingAsync();

            Assert.Single(loaded);
            Assert.Equal("242|18:30|101", loaded[0].TrainKey);
            Assert.Equal(2, loaded[0].MinSeats);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
