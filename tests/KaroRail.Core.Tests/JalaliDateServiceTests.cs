using KaroRail.Core.Dates;

namespace KaroRail.Core.Tests;

public class JalaliDateServiceTests
{
    [Fact]
    public void NormalizeGoDate_ConvertsPersianDigitsAndSlashes()
    {
        var normalized = JalaliDateService.NormalizeGoDate("۱۴۰۵/۰۶/۱۵");
        Assert.Equal("14050615", normalized);
        Assert.Equal("1405/06/15", JalaliDateService.ToDisplayDate(normalized));
    }

    [Fact]
    public void GetMonthView_HandlesMonthLengthsAndLeapEsfand()
    {
        var service = new JalaliDateService();

        var shahrivar = service.GetMonthView(1405, 6);
        Assert.Equal(31, shahrivar.Cells.Count);
        Assert.Equal("شهریور", shahrivar.MonthName);

        var leapEsfand = service.GetMonthView(1403, 12);
        var normalEsfand = service.GetMonthView(1404, 12);
        Assert.Equal(30, leapEsfand.Cells.Count);
        Assert.Equal(29, normalEsfand.Cells.Count);
    }

    [Fact]
    public void GetQuickDates_ReturnsThreeSequentialDaysStartingToday()
    {
        var fixedNow = new DateTime(2026, 8, 31, 10, 0, 0, DateTimeKind.Utc);
        var service = new JalaliDateService(() => fixedNow);

        var quick = service.GetQuickDates();

        Assert.Equal(3, quick.Count);
        Assert.Equal("امروز", quick[0].Label);
        Assert.Equal("فردا", quick[1].Label);
        Assert.Equal("پس‌فردا", quick[2].Label);
        Assert.NotEqual(quick[0].GoDate, quick[1].GoDate);
    }

    [Fact]
    public void IsDeparturePassed_UsesIranTimeWithGraceWindow()
    {
        // 1405/06/15 == 2026-09-06; 18:00 Iran == 14:30 UTC
        var beforeDepartureUtc = new DateTime(2026, 9, 6, 14, 20, 0, DateTimeKind.Utc);
        var withinGraceUtc = new DateTime(2026, 9, 6, 14, 33, 0, DateTimeKind.Utc);
        var afterGraceUtc = new DateTime(2026, 9, 6, 14, 40, 0, DateTimeKind.Utc);

        Assert.False(JalaliDateService.IsDeparturePassed("14050615", "18:00", beforeDepartureUtc));
        Assert.False(JalaliDateService.IsDeparturePassed("14050615", "18:00", withinGraceUtc));
        Assert.True(JalaliDateService.IsDeparturePassed("14050615", "18:00", afterGraceUtc));
    }
}
