using System.Text.Json.Serialization;

namespace KaroRail.Core.Models;

public static class KaroRailInfo
{
    public const string Name = "KaroRail";
    public const string Subtitle = "Raja Ticket Tracker";
    public const string PersianTitle = "کارو ریل — ردیاب بلیط رجا";
    public const string Version = "2.1.1";
    public const string Developer = "Karo";
    public const string GitHubRepoUrl = "https://github.com/Its-Karo/Raja-Ticket-Tracker";
    public const string LicenseName = "MIT";
}

public sealed record Station(
    int Code,
    string Name,
    string EnglishName,
    string Group,
    bool IsCarTicket);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TicketType
{
    Family,
    Car
}

public sealed record TrainSearchQuery(
    int FromCode,
    int ToCode,
    string GoDate,
    int Passengers = 1,
    TicketType TicketType = TicketType.Family);

public sealed record TrainOption(
    string TrainKey,
    string TrainNumber,
    string ExitTime,
    string ArrivalTime,
    string WagonType,
    string WagonName,
    string WagonInfo,
    string CompanyName,
    int Counting,
    string CostDisplay,
    string ShamsiDate);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SearchResultKind
{
    Ok,
    Empty,
    RateLimit,
    Blocked,
    AuthExpired,
    NetworkError,
    ApiError
}

public sealed record TrainSearchResult(
    SearchResultKind Kind,
    IReadOnlyList<TrainOption> Trains,
    string? ErrorMessage = null,
    int? HttpStatus = null,
    long LatencyMs = 0);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrackedStatus
{
    Watching,
    Available,
    Paused,
    Error,
    Expired
}

public sealed class TrackedTrainItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int FromCode { get; set; }
    public string FromName { get; set; } = string.Empty;
    public int ToCode { get; set; }
    public string ToName { get; set; } = string.Empty;
    public string GoDate { get; set; } = string.Empty;
    public int Passengers { get; set; } = 1;
    public TicketType TicketType { get; set; } = TicketType.Family;
    public string TrainKey { get; set; } = string.Empty;
    public string TrainNumber { get; set; } = string.Empty;
    public string ExitTime { get; set; } = string.Empty;
    public string ArrivalTime { get; set; } = string.Empty;
    public string WagonType { get; set; } = string.Empty;
    public string WagonName { get; set; } = string.Empty;
    public string WagonInfo { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public int MinSeats { get; set; } = 1;
    public bool IsPaused { get; set; }
    public TrackedStatus Status { get; set; } = TrackedStatus.Watching;
    public int LastCounting { get; set; }
    public int PreviousCounting { get; set; }
    public int ConsecutiveErrors { get; set; }
    public int PendingConfirmHits { get; set; }
    public int CheckCount { get; set; }
    public long LastLatencyMs { get; set; }
    public string LastCostDisplay { get; set; } = string.Empty;
    public string? LastError { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
    public DateTimeOffset? LastAvailableAt { get; set; }
    public DateTimeOffset? LastAlertAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AppSettings
{
    public const string DefaultTelegramApiUrl = "https://api.telegram.org";

    public int PollSeconds { get; set; } = 8;
    public int AlertRepeatMinutes { get; set; } = 10;
    public bool ConfirmBeforeAlert { get; set; }
    public string TelegramBotToken { get; set; } = string.Empty;
    public string TelegramChatId { get; set; } = string.Empty;
    public string TelegramApiBaseUrl { get; set; } = string.Empty;
    public string TelegramProxyUrl { get; set; } = string.Empty;
    public string RajaProxyUrl { get; set; } = string.Empty;
    public bool OpenBrowserOnAlert { get; set; } = true;
    public bool SoundAlertEnabled { get; set; } = true;
    public bool StartMinimized { get; set; }
    public bool AutoStartWindows { get; set; }
    public string Theme { get; set; } = "system";
}

public sealed record WatcherStatusSnapshot(
    bool IsGlobalPaused,
    bool IsPollingNow,
    bool IsAlarmActive,
    int ActiveTrackedCount,
    int TotalTrackedCount,
    int ActiveGroupCount,
    int EffectiveCycleSeconds,
    DateTimeOffset? LastCycleAt,
    string? LastError,
    long LastLatencyMs = 0,
    int TotalChecks = 0,
    DateTimeOffset? NextCheckAt = null,
    SearchResultKind? LastCycleKind = null);

public sealed record LogEntry(
    DateTimeOffset Timestamp,
    string Level,
    string Message);

public static class RajaUrlBuilder
{
    public static string BuildSearchUrl(
        int fromCode,
        int toCode,
        string goDate,
        int passengers,
        TicketType ticketType)
    {
        var typeStr = ticketType == TicketType.Car ? "Car" : "Family";
        return $"https://www.raja.ir/search?adult={passengers}&child=0&infant=0&movetype=1" +
               $"&ischarter=false&fs={fromCode}&ts={toCode}&godate={goDate}" +
               $"&tickettype={typeStr}&returndate=&numberpassenger={passengers}&mode=Train";
    }
}
