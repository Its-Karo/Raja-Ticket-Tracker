using Microsoft.Maui.Storage;

namespace KaroRail.Mobile.Services;

public sealed class MobilePreferences
{
    private const string VibrationKey = "karorail_android_vibration_enabled";
    private const string BypassSilentKey = "karorail_android_bypass_silent";

    public bool VibrationEnabled
    {
        get => Preferences.Default.Get(VibrationKey, true);
        set => Preferences.Default.Set(VibrationKey, value);
    }

    public bool BypassSilentMode
    {
        get => Preferences.Default.Get(BypassSilentKey, true);
        set => Preferences.Default.Set(BypassSilentKey, value);
    }
}
