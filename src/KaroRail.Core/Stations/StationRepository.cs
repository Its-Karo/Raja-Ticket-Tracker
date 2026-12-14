using System.Text;
using System.Text.Json;
using KaroRail.Core.Models;

namespace KaroRail.Core.Stations;

public interface IStationRepository
{
    IReadOnlyList<Station> Search(string? query, int limit = 30);
    Station? FindByCode(int code);
    void UpdateStations(IReadOnlyList<Station> stations);
}

public sealed class StationRepository : IStationRepository
{
    private readonly object _lock = new();
    private List<IndexedStation> _stations;
    private Dictionary<int, Station> _byCode;

    public StationRepository()
    {
        var loaded = LoadEmbeddedStations();
        (_stations, _byCode) = BuildIndex(loaded);
    }

    public Station? FindByCode(int code)
    {
        lock (_lock)
        {
            return _byCode.GetValueOrDefault(code);
        }
    }

    public void UpdateStations(IReadOnlyList<Station> stations)
    {
        if (stations.Count == 0)
            return;

        lock (_lock)
        {
            (_stations, _byCode) = BuildIndex(stations);
        }
    }

    public IReadOnlyList<Station> Search(string? query, int limit = 30)
    {
        limit = Math.Clamp(limit, 1, 1000);
        var normQuery = NormalizeText(query);

        lock (_lock)
        {
            if (string.IsNullOrEmpty(normQuery))
            {
                return _stations
                    .OrderByDescending(s => s.IsPopular)
                    .ThenBy(s => s.IsPopular ? s.OriginalIndex : int.MaxValue)
                    .ThenBy(s => s.Station.Name, StringComparer.Ordinal)
                    .Take(limit)
                    .Select(s => s.Station)
                    .ToList();
            }

            return _stations
                .Select(s => (Item: s, Score: ScoreMatch(s, normQuery)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Item.IsPopular)
                .ThenBy(x => x.Item.Station.Name, StringComparer.Ordinal)
                .Take(limit)
                .Select(x => x.Item.Station)
                .ToList();
        }
    }

    public static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Trim())
        {
            switch (ch)
            {
                case 'ي':
                case 'ى':
                case 'ئ':
                    sb.Append('ی');
                    break;
                case 'ك':
                    sb.Append('ک');
                    break;
                case 'ة':
                    sb.Append('ه');
                    break;
                case 'أ':
                case 'إ':
                case 'آ':
                    sb.Append('ا');
                    break;
                case '\u200c':
                    sb.Append(' ');
                    break;
                case >= '۰' and <= '۹':
                    sb.Append((char)('0' + (ch - '۰')));
                    break;
                case >= '٠' and <= '٩':
                    sb.Append((char)('0' + (ch - '٠')));
                    break;
                default:
                    sb.Append(char.ToLowerInvariant(ch));
                    break;
            }
        }
        return sb.ToString();
    }

    private static int ScoreMatch(IndexedStation s, string query)
    {
        if (s.CodeText == query || s.NormName == query || s.NormEnglish == query)
            return 1000;
        if (s.NormName.StartsWith(query, StringComparison.Ordinal))
            return 800;
        if (s.NormEnglish.StartsWith(query, StringComparison.Ordinal))
            return 700;
        if (s.NormName.Contains(query, StringComparison.Ordinal))
            return 500;
        if (s.NormEnglish.Contains(query, StringComparison.Ordinal))
            return 400;
        if (s.CodeText.StartsWith(query, StringComparison.Ordinal))
            return 300;

        if (IsLatinQuery(query))
        {
            var qPhonetic = NormalizePhoneticLatin(query);
            if (!string.IsNullOrEmpty(qPhonetic))
            {
                if (s.PhoneticEnglish == qPhonetic || s.PhoneticPersian == qPhonetic)
                    return 650;
                if (s.PhoneticEnglish.StartsWith(qPhonetic, StringComparison.Ordinal) ||
                    s.PhoneticPersian.StartsWith(qPhonetic, StringComparison.Ordinal))
                    return 450;
                if (qPhonetic.Length >= 4 &&
                    (s.PhoneticEnglish.Contains(qPhonetic, StringComparison.Ordinal) ||
                     s.PhoneticPersian.Contains(qPhonetic, StringComparison.Ordinal)))
                    return 320;
            }

            var qSkeleton = StripVowels(qPhonetic);
            if (qSkeleton.Length >= 3)
            {
                if (s.SkeletonEnglish == qSkeleton || s.SkeletonPersian == qSkeleton)
                    return 280;
                if (s.SkeletonEnglish.StartsWith(qSkeleton, StringComparison.Ordinal) ||
                    s.SkeletonPersian.StartsWith(qSkeleton, StringComparison.Ordinal))
                    return 240;
            }
        }
        return 0;
    }

    private static bool IsLatinQuery(string q)
        => q.Any(c => c is >= 'a' and <= 'z');

    private static string TransliteratePersianToLatin(string normFa)
    {
        var sb = new StringBuilder(normFa.Length * 2);
        foreach (var ch in normFa)
        {
            sb.Append(ch switch
            {
                'ا' => "a",
                'ب' => "b",
                'پ' => "p",
                'ت' or 'ط' => "t",
                'ث' or 'س' or 'ص' => "s",
                'ج' => "j",
                'چ' => "ch",
                'ح' or 'ه' => "h",
                'خ' => "kh",
                'د' => "d",
                'ذ' or 'ز' or 'ض' or 'ظ' => "z",
                'ر' => "r",
                'ژ' => "zh",
                'ش' => "sh",
                'ع' or 'ء' => "",
                'غ' or 'ق' => "gh",
                'ف' => "f",
                'ک' => "k",
                'گ' => "g",
                'ل' => "l",
                'م' => "m",
                'ن' => "n",
                'و' => "u",
                'ی' => "i",
                _ => ch.ToString()
            });
        }
        return sb.ToString();
    }

    private static string NormalizePhoneticLatin(string latin)
    {
        if (string.IsNullOrWhiteSpace(latin))
            return string.Empty;

        var s = latin.Trim().ToLowerInvariant()
            .Replace("oo", "u", StringComparison.Ordinal)
            .Replace("ou", "u", StringComparison.Ordinal)
            .Replace("ee", "i", StringComparison.Ordinal)
            .Replace("ei", "i", StringComparison.Ordinal)
            .Replace("ie", "i", StringComparison.Ordinal)
            .Replace("gh", "q", StringComparison.Ordinal)
            .Replace("kh", "x", StringComparison.Ordinal)
            .Replace("sh", "S", StringComparison.Ordinal)
            .Replace("ch", "C", StringComparison.Ordinal)
            .Replace("zh", "Z", StringComparison.Ordinal)
            .Replace("ph", "f", StringComparison.Ordinal);

        var sb = new StringBuilder(s.Length);
        char prev = '\0';
        foreach (var raw in s)
        {
            var c = raw switch
            {
                'o' => 'u',
                'e' => 'i',
                'w' => 'v',
                _ => raw
            };
            if (!char.IsLetterOrDigit(c))
                continue;
            if (c == prev)
                continue;
            sb.Append(c);
            prev = c;
        }
        return sb.ToString();
    }

    private static string StripVowels(string phonetic)
    {
        if (string.IsNullOrEmpty(phonetic))
            return string.Empty;
        var sb = new StringBuilder(phonetic.Length);
        foreach (var c in phonetic)
        {
            if (c is not ('a' or 'e' or 'i' or 'o' or 'u' or 'h'))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static List<Station> LoadEmbeddedStations()
    {
        var assembly = typeof(StationRepository).Assembly;
        using var stream = assembly.GetManifestResourceStream("KaroRail.Core.station.json")
            ?? throw new InvalidOperationException("Embedded resource KaroRail.Core.station.json was not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var json = reader.ReadToEnd();
        return JsonSerializer.Deserialize<List<Station>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? [];
    }

    private static (List<IndexedStation>, Dictionary<int, Station>) BuildIndex(IEnumerable<Station> raw)
    {
        var seen = new HashSet<int>();
        var list = new List<IndexedStation>();
        var dict = new Dictionary<int, Station>();

        var index = 0;
        foreach (var item in raw)
        {
            if (item.Code <= 0 || string.IsNullOrWhiteSpace(item.Name) || !seen.Add(item.Code))
                continue;

            var clean = item with
            {
                Name = item.Name.Trim(),
                EnglishName = (item.EnglishName ?? string.Empty).Trim(),
                Group = (item.Group ?? string.Empty).Trim()
            };
            var normName = NormalizeText(clean.Name);
            var normEn = NormalizeText(clean.EnglishName);
            var phEn = NormalizePhoneticLatin(normEn);
            var phFa = NormalizePhoneticLatin(TransliteratePersianToLatin(normName));
            dict[clean.Code] = clean;
            list.Add(new IndexedStation(
                clean,
                normName,
                normEn,
                clean.Code.ToString(),
                !string.IsNullOrWhiteSpace(clean.Group),
                index++,
                phEn,
                phFa,
                StripVowels(phEn),
                StripVowels(phFa)));
        }

        return (list, dict);
    }

    private sealed record IndexedStation(
        Station Station,
        string NormName,
        string NormEnglish,
        string CodeText,
        bool IsPopular,
        int OriginalIndex,
        string PhoneticEnglish,
        string PhoneticPersian,
        string SkeletonEnglish,
        string SkeletonPersian);
}
