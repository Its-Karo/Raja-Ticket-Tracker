using System.Globalization;
using System.Text;

namespace KaroRail.Core.Dates;

public sealed record JalaliDayCell(
    int Year,
    int Month,
    int Day,
    string GoDate,
    string DisplayDate,
    bool IsToday,
    bool IsPast,
    bool IsHoliday);

public sealed record JalaliMonthView(
    int Year,
    int Month,
    string MonthName,
    int LeadingEmptyDays,
    IReadOnlyList<JalaliDayCell> Cells);

public sealed record JalaliQuickDate(
    string Label,
    string GoDate,
    string DisplayDate,
    string WeekdayName);

public sealed class JalaliDateService(Func<DateTime>? utcNowProvider = null)
{
    private static readonly PersianCalendar Calendar = new();
    private static readonly string[] MonthNames =
    [
        "", "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
    ];

    private readonly Func<DateTime> _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);

    // Iran permanently abolished DST in 2022, so UTC+03:30 applies year-round.
    public static DateTime ToIranLocalTime(DateTime utcNow)
        => utcNow.ToUniversalTime().AddHours(3).AddMinutes(30);

    public DateTime GetIranTodayDate() => ToIranLocalTime(_utcNowProvider()).Date;

    public string GetTodayGoDate()
    {
        var dt = GetIranTodayDate();
        return $"{Calendar.GetYear(dt):D4}{Calendar.GetMonth(dt):D2}{Calendar.GetDayOfMonth(dt):D2}";
    }

    public (int Year, int Month) GetCurrentYearMonth()
    {
        var dt = GetIranTodayDate();
        return (Calendar.GetYear(dt), Calendar.GetMonth(dt));
    }

    public static string NormalizeGoDate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var sb = new StringBuilder(8);
        foreach (var ch in input)
        {
            if (ch is >= '0' and <= '9')
                sb.Append(ch);
            else if (ch is >= '۰' and <= '۹')
                sb.Append((char)('0' + (ch - '۰')));
            else if (ch is >= '٠' and <= '٩')
                sb.Append((char)('0' + (ch - '٠')));
        }
        return sb.Length == 8 ? sb.ToString() : string.Empty;
    }

    public static string ToDisplayDate(string? goDate)
    {
        var norm = NormalizeGoDate(goDate);
        return norm.Length == 8
            ? $"{norm[..4]}/{norm[4..6]}/{norm[6..8]}"
            : goDate ?? string.Empty;
    }

    public static bool IsDeparturePassed(string? goDate, string? exitTime, DateTime utcNow, int graceMinutes = 5)
    {
        var norm = NormalizeGoDate(goDate);
        if (norm.Length != 8 ||
            !int.TryParse(norm[..4], out var y) ||
            !int.TryParse(norm[4..6], out var m) ||
            !int.TryParse(norm[6..8], out var d))
        {
            return false;
        }

        try
        {
            var iranNow = ToIranLocalTime(utcNow);
            var (hour, minute) = ParseTime(exitTime);
            var departureIran = Calendar.ToDateTime(y, m, d, hour, minute, 0, 0);
            return iranNow > departureIran.AddMinutes(graceMinutes);
        }
        catch
        {
            return false;
        }
    }

    private static (int Hour, int Minute) ParseTime(string? time)
    {
        if (string.IsNullOrWhiteSpace(time))
            return (23, 59);

        var parts = time.Trim().Split(':');
        if (parts.Length >= 2 &&
            int.TryParse(parts[0], out var h) && h is >= 0 and <= 23 &&
            int.TryParse(parts[1], out var min) && min is >= 0 and <= 59)
        {
            return (h, min);
        }
        return (23, 59);
    }

    public JalaliMonthView GetMonthView(int year, int month)
    {
        if (month < 1 || month > 12)
            throw new ArgumentOutOfRangeException(nameof(month));

        var todayIran = GetIranTodayDate();
        var daysInMonth = Calendar.GetDaysInMonth(year, month);
        var firstDayGregorian = Calendar.ToDateTime(year, month, 1, 0, 0, 0, 0);
        var leadingEmpty = GetPersianWeekdayIndex(firstDayGregorian.DayOfWeek);

        var cells = new List<JalaliDayCell>(daysInMonth);
        for (var day = 1; day <= daysInMonth; day++)
        {
            var gDate = Calendar.ToDateTime(year, month, day, 0, 0, 0, 0).Date;
            var goDate = $"{year:D4}{month:D2}{day:D2}";
            var display = $"{year:D4}/{month:D2}/{day:D2}";
            var isToday = gDate == todayIran;
            var isPast = gDate < todayIran;
            var isHoliday = gDate.DayOfWeek == DayOfWeek.Friday;
            cells.Add(new JalaliDayCell(year, month, day, goDate, display, isToday, isPast, isHoliday));
        }

        return new JalaliMonthView(year, month, MonthNames[month], leadingEmpty, cells);
    }

    public IReadOnlyList<JalaliQuickDate> GetQuickDates()
    {
        var today = GetIranTodayDate();
        var labels = new[] { "امروز", "فردا", "پس‌فردا" };
        var list = new List<JalaliQuickDate>(3);

        for (var i = 0; i < 3; i++)
        {
            var dt = today.AddDays(i);
            var y = Calendar.GetYear(dt);
            var m = Calendar.GetMonth(dt);
            var d = Calendar.GetDayOfMonth(dt);
            var goDate = $"{y:D4}{m:D2}{d:D2}";
            var display = $"{y:D4}/{m:D2}/{d:D2}";
            list.Add(new JalaliQuickDate(labels[i], goDate, display, GetWeekdayName(dt.DayOfWeek)));
        }
        return list;
    }

    private static int GetPersianWeekdayIndex(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Saturday => 0,
        DayOfWeek.Sunday => 1,
        DayOfWeek.Monday => 2,
        DayOfWeek.Tuesday => 3,
        DayOfWeek.Wednesday => 4,
        DayOfWeek.Thursday => 5,
        DayOfWeek.Friday => 6,
        _ => 0
    };

    private static string GetWeekdayName(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Saturday => "شنبه",
        DayOfWeek.Sunday => "یکشنبه",
        DayOfWeek.Monday => "دوشنبه",
        DayOfWeek.Tuesday => "سه‌شنبه",
        DayOfWeek.Wednesday => "چهارشنبه",
        DayOfWeek.Thursday => "پنج‌شنبه",
        DayOfWeek.Friday => "جمعه",
        _ => ""
    };
}
