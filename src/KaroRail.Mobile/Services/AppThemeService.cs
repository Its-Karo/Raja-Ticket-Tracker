using Microsoft.JSInterop;

namespace KaroRail.Mobile.Services;

public sealed class AppThemeService
{
    public async Task ApplyAsync(IJSRuntime js, string? theme)
    {
        var normalized = theme is "light" or "dark" ? theme : "light dark";
        try
        {
            await js.InvokeVoidAsync("karoMobileSetTheme", normalized);
        }
        catch
        {
            // Ignore if WebView JS runtime is not initialized yet.
        }
    }
}
