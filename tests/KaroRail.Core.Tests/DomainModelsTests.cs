using KaroRail.Core.Models;

namespace KaroRail.Core.Tests;

public class DomainModelsTests
{
    [Fact]
    public void EmbeddedStationJsonResource_ExistsAndIsNotEmpty()
    {
        var assembly = typeof(Station).Assembly;
        using var stream = assembly.GetManifestResourceStream("KaroRail.Core.station.json");
        Assert.NotNull(stream);
        Assert.True(stream.Length > 1000);
    }

    [Fact]
    public void RajaUrlBuilder_BuildSearchUrl_FormatsExpectedRajaLink()
    {
        var url = RajaUrlBuilder.BuildSearchUrl(189, 1, "14050615", 2, TicketType.Family);

        Assert.Equal(
            "https://www.raja.ir/search?adult=2&child=0&infant=0&movetype=1&ischarter=false&fs=189&ts=1&godate=14050615&tickettype=Family&returndate=&numberpassenger=2&mode=Train",
            url);
    }

    [Fact]
    public void AppSettings_DefaultsHaveZeroHardcodedSecretsOrPrivateGateways()
    {
        var settings = new AppSettings();

        Assert.Equal(string.Empty, settings.TelegramApiBaseUrl);
        Assert.Equal(string.Empty, settings.TelegramBotToken);
        Assert.Equal(string.Empty, settings.TelegramChatId);
        Assert.Equal(8, settings.PollSeconds);
        Assert.False(settings.ConfirmBeforeAlert);
    }

    [Fact]
    public void KaroRailInfo_ExposesKaroBrandingAndRepoMetadata()
    {
        Assert.Equal("KaroRail", KaroRailInfo.Name);
        Assert.Equal("Raja Ticket Tracker", KaroRailInfo.Subtitle);
        Assert.Equal("Karo", KaroRailInfo.Developer);
        Assert.Equal("MIT", KaroRailInfo.LicenseName);
        Assert.Equal("https://github.com/Its-Karo/Raja-Ticket-Tracker", KaroRailInfo.GitHubRepoUrl);
    }
}
