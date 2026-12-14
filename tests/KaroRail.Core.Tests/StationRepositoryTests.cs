using KaroRail.Core.Stations;

namespace KaroRail.Core.Tests;

public class StationRepositoryTests
{
    [Fact]
    public void EmbeddedStations_LoadAndDeduplicateByCode()
    {
        var repo = new StationRepository();
        var all = repo.Search(null, limit: 500);

        Assert.True(all.Count > 100);
        Assert.Equal(all.Count, all.Select(s => s.Code).Distinct().Count());
    }

    [Fact]
    public void Search_EmptyQuery_PrioritizesPopularStations()
    {
        var repo = new StationRepository();
        var top = repo.Search("", limit: 10);

        Assert.Contains(top, s => s.Code == 1);
        Assert.Contains(top, s => s.Code == 191);
        Assert.True(top.All(s => !string.IsNullOrWhiteSpace(s.Group)));
    }

    [Fact]
    public void Search_NormalizesArabicYehAndKafInPersianQuery()
    {
        var repo = new StationRepository();

        var results = repo.Search("رباط كريم", limit: 10);
        Assert.Contains(results, s => s.Code == 344);
    }

    [Fact]
    public void Search_MatchesEnglishNameAndStationCode()
    {
        var repo = new StationRepository();

        var byEnglish = repo.Search("mashad", limit: 10);
        Assert.Contains(byEnglish, s => s.Code == 191);

        var byCode = repo.Search("191", limit: 10);
        Assert.Contains(byCode, s => s.Code == 191);
    }

    [Theory]
    [InlineData("uromieh", 448)]
    [InlineData("mashhad", 191)]
    [InlineData("maragheh", 189)]
    [InlineData("esfahan", 21)]
    [InlineData("۱۸۹", 189)]
    public void Search_MatchesStandardFinglishAndPersianDigits(string query, int expectedCode)
    {
        var repo = new StationRepository();
        var results = repo.Search(query, limit: 10);
        Assert.Contains(results, s => s.Code == expectedCode);
    }
}
