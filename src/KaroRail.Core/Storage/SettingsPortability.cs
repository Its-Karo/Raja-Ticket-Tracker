using System.Text.Json;
using System.Text.Json.Serialization;
using KaroRail.Core.Models;

namespace KaroRail.Core.Storage;

public static class SettingsPortability
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ExportJson(AppSettings settings)
    {
        var copy = CloneAndNormalize(settings);
        return JsonSerializer.Serialize(copy, Options);
    }

    public static bool TryImportJson(string? json, out AppSettings? settings, out string? error)
    {
        settings = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "فایل یا متن تنظیمات خالی است.";
            return false;
        }

        var clean = json.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (!clean.StartsWith('{'))
        {
            error = "ساختار JSON تنظیمات باید یک آبجکت معتبر باشد.";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<AppSettings>(clean, Options);
            if (parsed is null)
            {
                error = "ساختار JSON تنظیمات معتبر نیست.";
                return false;
            }
            settings = CloneAndNormalize(parsed);
            return true;
        }
        catch (Exception ex)
        {
            error = $"خطا در خواندن JSON تنظیمات: {ex.Message}";
            return false;
        }
    }

    private static AppSettings CloneAndNormalize(AppSettings s)
    {
        var copy = new AppSettings
        {
            PollSeconds = s.PollSeconds,
            AlertRepeatMinutes = s.AlertRepeatMinutes,
            ConfirmBeforeAlert = s.ConfirmBeforeAlert,
            TelegramBotToken = s.TelegramBotToken,
            TelegramChatId = s.TelegramChatId,
            TelegramApiBaseUrl = s.TelegramApiBaseUrl,
            TelegramProxyUrl = s.TelegramProxyUrl,
            RajaProxyUrl = s.RajaProxyUrl,
            OpenBrowserOnAlert = s.OpenBrowserOnAlert,
            SoundAlertEnabled = s.SoundAlertEnabled,
            StartMinimized = s.StartMinimized,
            AutoStartWindows = s.AutoStartWindows,
            Theme = s.Theme
        };
        JsonAppStorage.NormalizeSettings(copy);
        return copy;
    }
}
