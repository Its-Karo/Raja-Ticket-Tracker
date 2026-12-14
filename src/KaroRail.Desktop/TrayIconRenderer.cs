using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace KaroRail.Desktop;

public enum TrayVisualState
{
    Watching,
    Paused,
    Error,
    Alert
}

public static class TrayIconRenderer
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    public static Icon CreateIcon(TrayVisualState state)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        var bg = state switch
        {
            TrayVisualState.Alert => Color.FromArgb(220, 38, 38),
            TrayVisualState.Error => Color.FromArgb(217, 119, 6),
            TrayVisualState.Paused => Color.FromArgb(71, 85, 105),
            _ => Color.FromArgb(29, 78, 216)
        };

        using var bgBrush = new SolidBrush(bg);
        using var path = RoundedRect(new RectangleF(1, 1, 30, 30), 8);
        g.FillPath(bgBrush, path);

        // Crisp Karo "K" monogram + rail underline for instant brand recognition in tray.
        using var whitePen = new Pen(Color.White, 3.1f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLine(whitePen, 9.5f, 7.5f, 9.5f, 22.5f);
        g.DrawLines(whitePen, [new PointF(21.5f, 8.0f), new PointF(12.2f, 15.0f), new PointF(21.5f, 22.0f)]);

        var railColor = state == TrayVisualState.Alert
            ? Color.FromArgb(254, 240, 138)
            : Color.FromArgb(56, 189, 248);
        using var railPen = new Pen(railColor, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(railPen, 7f, 26f, 25f, 26f);

        if (state is TrayVisualState.Watching or TrayVisualState.Alert or TrayVisualState.Error)
        {
            var dotColor = state switch
            {
                TrayVisualState.Alert => Color.FromArgb(250, 204, 21),
                TrayVisualState.Error => Color.FromArgb(254, 243, 199),
                _ => Color.FromArgb(16, 185, 129)
            };
            using var dotBrush = new SolidBrush(dotColor);
            using var ringPen = new Pen(bg, 1.5f);
            g.FillEllipse(dotBrush, 21.5f, 2f, 8.5f, 8.5f);
            g.DrawEllipse(ringPen, 21.5f, 2f, 8.5f, 8.5f);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
