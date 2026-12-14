using Android;
using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using KaroRail.Mobile.Platforms.Android;
using KaroRail.Mobile.Services;

namespace KaroRail.Mobile;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private const int NotificationPermissionRequestCode = 5001;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        AndroidAlertDispatcher.EnsureNotificationChannels();
        RequestNotificationPermissionIfNeeded();
    }

    protected override void OnResume()
    {
        base.OnResume();
        AndroidAlertDispatcher.IsAppInForeground = true;
        IPlatformApplication.Current?.Services.GetService<AndroidServiceCoordinator>()?.SyncNow();
    }

    protected override void OnPause()
    {
        AndroidAlertDispatcher.IsAppInForeground = false;
        base.OnPause();
    }

    public static void RequestNotificationPermissionIfNeeded()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
            return;

        var activity = Platform.CurrentActivity;
        if (activity is null)
            return;

        if (ContextCompat.CheckSelfPermission(activity, Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            ActivityCompat.RequestPermissions(
                activity,
                [Manifest.Permission.PostNotifications],
                NotificationPermissionRequestCode);
        }
    }
}
