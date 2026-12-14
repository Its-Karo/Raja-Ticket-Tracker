using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KaroRail.Core.Models;
using KaroRail.Core.Watcher;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace KaroRail.Desktop;

public sealed class MainForm : Form
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmUseImmersiveDarkModeLegacy = 19;
    private const int DwmBorderColor = 34;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    private readonly string _appUrl;
    private readonly WatcherEngine _engine;
    private readonly WindowsAlertDispatcher _alerts;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly KaroTrayMenu _trayMenu;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly ToolStripMenuItem _togglePauseMenuItem;
    private readonly ToolStripMenuItem _silenceMenuItem;

    private Icon _currentIcon;
    private TrayVisualState _currentVisualState = TrayVisualState.Watching;
    private bool _isExplicitExit;
    private bool _shownTrayHint;
    private bool _allowVisible;

    public MainForm(string appUrl, WatcherEngine engine, WindowsAlertDispatcher alerts, bool startMinimized)
    {
        _appUrl = appUrl;
        _engine = engine;
        _alerts = alerts;
        _allowVisible = !startMinimized;

        Text = $"{KaroRailInfo.Name} — {KaroRailInfo.Subtitle}";
        Width = 1260;
        Height = 820;
        MinimumSize = new Size(920, 620);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;

        _currentIcon = TrayIconRenderer.CreateIcon(TrayVisualState.Watching);
        Icon = _currentIcon;

        _webView = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(_webView);

        ApplyWindowTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _trayMenu = new KaroTrayMenu();

        _statusMenuItem = new ToolStripMenuItem("آماده به کار") { Enabled = false, Tag = "header" };
        var openItem = new ToolStripMenuItem("باز کردن پنجره") { Tag = "open" };
        openItem.Click += (_, _) => RestoreFromTray();

        _togglePauseMenuItem = new ToolStripMenuItem("مکث پایش سراسری") { Tag = "toggle" };
        _togglePauseMenuItem.Click += async (_, _) =>
        {
            var s = _engine.GetStatusSnapshot();
            await _engine.SetGlobalPausedAsync(!s.IsGlobalPaused);
        };

        _silenceMenuItem = new ToolStripMenuItem("قطع صدای آژیر") { Enabled = false, Tag = "silence" };
        _silenceMenuItem.Click += (_, _) => _alerts.SilenceAlarm();

        var exitItem = new ToolStripMenuItem("خروج کامل") { Tag = "exit" };
        exitItem.Click += async (_, _) => await ExitApplicationAsync();

        _trayMenu.Items.AddRange(
        [
            _statusMenuItem,
            new ToolStripSeparator(),
            openItem,
            _togglePauseMenuItem,
            _silenceMenuItem,
            new ToolStripSeparator(),
            exitItem
        ]);
        _trayMenu.Opening += (_, _) =>
        {
            _trayMenu.ApplyTheme(ResolveIsDarkTheme(), _currentVisualState);
        };

        _trayIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            Text = $"{KaroRailInfo.Name} — {KaroRailInfo.Subtitle}",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                RestoreFromTray();
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        _alerts.ShowBalloonCallback = (title, body) => RunOnUi(() =>
        {
            if (!_isExplicitExit && !IsDisposed)
                _trayIcon.ShowBalloonTip(5000, title, body, ToolTipIcon.Info);
        });
        _alerts.AlarmStateChanged += OnAlarmStateChanged;
        _engine.StatusChanged += OnEngineStatusChanged;

        Load += async (_, _) =>
        {
            await InitializeWebViewAsync();
            RefreshTrayVisuals();
        };

        FormClosing += (_, e) =>
        {
            if (!_isExplicitExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!_shownTrayHint)
                {
                    _shownTrayHint = true;
                    _trayIcon.ShowBalloonTip(
                        3500,
                        $"{KaroRailInfo.Name} در پس‌زمینه فعال است",
                        "برای باز کردن دوباره یا خروج کامل از آیکون کنار ساعت استفاده کنید.",
                        ToolTipIcon.Info);
                }
            }
            else
            {
                _isExplicitExit = true;
                _trayIcon.Visible = false;
            }
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyWindowTheme();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowVisible && value)
        {
            if (!IsHandleCreated)
                CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
        => RunOnUi(ApplyWindowTheme);

    private void OnAlarmStateChanged(bool _) => RunOnUi(RefreshTrayVisuals);

    private void OnEngineStatusChanged(WatcherStatusSnapshot status)
    {
        RunOnUi(() =>
        {
            RefreshTrayVisuals(status);
            ApplyWindowTheme();
            WindowsStartupHelper.ApplyAutoStart(_engine.GetSettingsSnapshot().AutoStartWindows);
        });
    }

    private void ApplyWindowTheme()
    {
        if (IsDisposed)
            return;

        var dark = ResolveIsDarkTheme();
        var canvas = dark ? Color.FromArgb(9, 9, 11) : Color.FromArgb(248, 250, 252);
        BackColor = canvas;
        _trayMenu?.ApplyTheme(dark, _currentVisualState);
        try { _webView.DefaultBackgroundColor = canvas; } catch { }

        if (!IsHandleCreated)
            return;

        var darkFlag = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref darkFlag, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkModeLegacy, ref darkFlag, sizeof(int));

        // Match Windows 11 DWM caption bar and border directly to .app-header surface tokens.
        var captionColor = dark ? ToColorRef(18, 18, 21) : ToColorRef(255, 255, 255);
        var textColor = dark ? ToColorRef(244, 244, 245) : ToColorRef(15, 23, 42);
        var borderColor = dark ? ToColorRef(39, 39, 42) : ToColorRef(226, 232, 240);
        _ = DwmSetWindowAttribute(Handle, DwmCaptionColor, ref captionColor, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmTextColor, ref textColor, sizeof(int));
        _ = DwmSetWindowAttribute(Handle, DwmBorderColor, ref borderColor, sizeof(int));
    }

    private bool ResolveIsDarkTheme()
    {
        var pref = _engine.GetSettingsSnapshot().Theme;
        if (string.Equals(pref, "dark", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(pref, "light", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v)
                return v == 0;
        }
        catch { }

        return true;
    }

    private static int ToColorRef(int r, int g, int b) => r | (g << 8) | (b << 16);

    public void RequestGracefulExit() => RunOnUi(() => _ = ExitApplicationAsync());

    public void RestoreFromTray()
    {
        if (InvokeRequired)
        {
            BeginInvoke(RestoreFromTray);
            return;
        }
        _allowVisible = true;
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private async Task InitializeWebViewAsync()
    {
        var userDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KaroRail",
            "WebView2");
        Directory.CreateDirectory(userDataDir);

        var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
        await _webView.EnsureCoreWebView2Async(env);

        _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
        _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        _webView.CoreWebView2.NewWindowRequested += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Uri) &&
                !args.Uri.StartsWith(_appUrl, StringComparison.OrdinalIgnoreCase))
            {
                args.Handled = true;
                try
                {
                    Process.Start(new ProcessStartInfo(args.Uri) { UseShellExecute = true });
                }
                catch { }
            }
        };

        _webView.Source = new Uri(_appUrl);
    }

    private void RefreshTrayVisuals() => RefreshTrayVisuals(_engine.GetStatusSnapshot());

    private void RefreshTrayVisuals(WatcherStatusSnapshot status)
    {
        if (_isExplicitExit || IsDisposed)
            return;

        var visual = status.IsAlarmActive
            ? TrayVisualState.Alert
            : status.IsGlobalPaused || status.ActiveTrackedCount == 0
                ? TrayVisualState.Paused
                : !string.IsNullOrWhiteSpace(status.LastError)
                    ? TrayVisualState.Error
                    : TrayVisualState.Watching;

        _currentVisualState = visual;
        var newIcon = TrayIconRenderer.CreateIcon(visual);
        var oldIcon = _currentIcon;
        _currentIcon = newIcon;
        Icon = newIcon;
        _trayIcon.Icon = newIcon;
        oldIcon.Dispose();

        var shortStatus = status.IsAlarmActive
            ? "ظرفیت آزاد شد!"
            : status.IsGlobalPaused
                ? "پایش متوقف است"
                : !string.IsNullOrWhiteSpace(status.LastError)
                    ? $"خطای موقت ({status.ActiveTrackedCount} قطار)"
                    : status.ActiveTrackedCount == 0
                        ? "آماده — قطاری در صف نیست"
                        : $"{status.ActiveTrackedCount} قطار در حال پایش";

        var tooltip = $"{KaroRailInfo.Name} — {shortStatus}";
        _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        _statusMenuItem.Text = shortStatus;
        _togglePauseMenuItem.Text = status.IsGlobalPaused ? "شروع پایش سراسری" : "مکث پایش سراسری";
        _silenceMenuItem.Enabled = status.IsAlarmActive;
        _trayMenu.ApplyTheme(ResolveIsDarkTheme(), visual);
    }

    private async Task ExitApplicationAsync()
    {
        _isExplicitExit = true;
        _trayIcon.Visible = false;
        _alerts.AlarmStateChanged -= OnAlarmStateChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        try
        {
            await _engine.StopAsync("خروج کاربر");
        }
        catch { }
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _isExplicitExit = true;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _alerts.AlarmStateChanged -= OnAlarmStateChanged;
            _engine.StatusChanged -= OnEngineStatusChanged;
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayMenu.Dispose();
            _currentIcon.Dispose();
            _alerts.Dispose();
        }
        base.Dispose(disposing);
    }

    private void RunOnUi(Action action)
    {
        if (_isExplicitExit || IsDisposed) return;
        if (InvokeRequired)
            BeginInvoke(action);
        else
            action();
    }
}
