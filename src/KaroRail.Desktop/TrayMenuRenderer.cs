using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KaroRail.Core.Models;

namespace KaroRail.Desktop;

/// <summary>
/// Custom dark/light-aware system tray context menu matching KaroRail's UI tokens and Windows 11 DWM corners.
/// </summary>
public sealed class KaroTrayMenu : ContextMenuStrip
{
    private const int DwmWindowCornerPreference = 33;
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmBorderColor = 34;
    private const int DwmCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    private readonly TrayMenuRenderer _renderer;

    public KaroTrayMenu()
    {
        _renderer = new TrayMenuRenderer();
        Renderer = _renderer;
        ShowImageMargin = false;
        ShowCheckMargin = false;
        DropShadowEnabled = true;
        RightToLeft = RightToLeft.Yes;
        Padding = new Padding(6);
        Font = ResolveUiFont(9.5f);
        ApplyTheme(isDark: true, TrayVisualState.Watching);
    }

    public void ApplyTheme(bool isDark, TrayVisualState state)
    {
        _renderer.IsDark = isDark;
        _renderer.State = state;
        BackColor = isDark ? Color.FromArgb(18, 18, 21) : Color.FromArgb(255, 255, 255);
        ForeColor = isDark ? Color.FromArgb(244, 244, 245) : Color.FromArgb(15, 23, 42);
        UpdateWindowAttributes();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateWindowAttributes();
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
    {
        base.OnOpening(e);
        UpdateWindowAttributes();
        RecalculateItemBounds();
    }

    private void RecalculateItemBounds()
    {
        var scale = Math.Max(1f, DeviceDpi / 96f);
        var minWidth = (int)Math.Round(248 * scale);

        foreach (ToolStripItem item in Items)
        {
            if (item is ToolStripSeparator)
                continue;
            var measured = TextRenderer.MeasureText(item.Text ?? string.Empty, item.Font).Width + (int)Math.Round(72 * scale);
            if (measured > minWidth)
                minWidth = measured;
        }

        foreach (ToolStripItem item in Items)
        {
            if (item is ToolStripSeparator)
            {
                item.AutoSize = false;
                item.Size = new Size(minWidth, (int)Math.Round(10 * scale));
                continue;
            }

            item.AutoSize = false;
            var h = Equals(item.Tag, "header") ? (int)Math.Round(54 * scale) : (int)Math.Round(36 * scale);
            item.Size = new Size(minWidth, h);
        }
    }

    private void UpdateWindowAttributes()
    {
        if (!IsHandleCreated)
            return;

        var round = DwmCornerRound;
        _ = DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref round, sizeof(int));

        var darkFlag = _renderer.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref darkFlag, sizeof(int));

        var border = _renderer.IsDark ? ToColorRef(45, 45, 53) : ToColorRef(203, 213, 225);
        _ = DwmSetWindowAttribute(Handle, DwmBorderColor, ref border, sizeof(int));
    }

    private static int ToColorRef(int r, int g, int b) => r | (g << 8) | (b << 16);

    private static Font ResolveUiFont(float size)
    {
        using var fonts = new InstalledFontCollection();
        var hasVazir = fonts.Families.Any(f => string.Equals(f.Name, "Vazirmatn", StringComparison.OrdinalIgnoreCase));
        var family = hasVazir ? "Vazirmatn" : "Segoe UI";
        return new Font(family, size, FontStyle.Regular, GraphicsUnit.Point);
    }
}

internal sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
{
    public bool IsDark { get; set; } = true;
    public TrayVisualState State { get; set; } = TrayVisualState.Watching;

    public TrayMenuRenderer() : base(new NoMarginColorTable())
    {
        RoundedEdges = true;
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var borderColor = IsDark ? Color.FromArgb(45, 45, 53) : Color.FromArgb(226, 232, 240);
        using var pen = new Pen(borderColor, 1f);
        var bounds = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        e.Graphics.DrawRectangle(pen, bounds);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var surface = IsDark ? Color.FromArgb(18, 18, 21) : Color.FromArgb(255, 255, 255);
        using var brush = new SolidBrush(surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (Equals(e.Item.Tag, "header"))
        {
            RenderHeaderItem(g, e.Item);
            return;
        }

        if (!e.Item.Selected || !e.Item.Enabled)
            return;

        var isDanger = Equals(e.Item.Tag, "exit") || Equals(e.Item.Tag, "silence");
        var hoverBg = isDanger
            ? (IsDark ? Color.FromArgb(55, 239, 68, 68) : Color.FromArgb(28, 220, 38, 38))
            : (IsDark ? Color.FromArgb(32, 32, 38) : Color.FromArgb(239, 246, 255));
        var hoverBorder = isDanger
            ? (IsDark ? Color.FromArgb(120, 239, 68, 68) : Color.FromArgb(90, 220, 38, 38))
            : (IsDark ? Color.FromArgb(56, 56, 66) : Color.FromArgb(191, 219, 254));

        var rect = new RectangleF(2, 2, e.Item.Width - 4, e.Item.Height - 4);
        using var path = RoundedRect(rect, 7f);
        using var bgBrush = new SolidBrush(hoverBg);
        using var borderPen = new Pen(hoverBorder, 1f);
        g.FillPath(bgBrush, path);
        g.DrawPath(borderPen, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (Equals(e.Item.Tag, "header"))
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var isDanger = Equals(e.Item.Tag, "exit") || Equals(e.Item.Tag, "silence");
        var textColor = !e.Item.Enabled
            ? (IsDark ? Color.FromArgb(88, 88, 98) : Color.FromArgb(148, 163, 184))
            : isDanger && e.Item.Selected
                ? (IsDark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38))
                : (IsDark ? Color.FromArgb(244, 244, 245) : Color.FromArgb(15, 23, 42));

        var iconColor = !e.Item.Enabled
            ? textColor
            : Equals(e.Item.Tag, "open")
                ? (IsDark ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235))
                : isDanger
                    ? (IsDark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38))
                    : (IsDark ? Color.FromArgb(161, 161, 170) : Color.FromArgb(71, 85, 105));

        var glyphX = e.Item.Width - 26f;
        var glyphY = (e.Item.Height - 14f) / 2f;
        DrawGlyph(g, e.Item.Tag?.ToString(), new RectangleF(glyphX, glyphY, 14f, 14f), iconColor);

        var textBounds = new Rectangle(12, 0, Math.Max(40, e.Item.Width - 46), e.Item.Height);
        var flags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, e.Item.Text, e.Item.Font, textBounds, textColor, flags);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var lineColor = IsDark ? Color.FromArgb(39, 39, 44) : Color.FromArgb(226, 232, 240);
        using var pen = new Pen(lineColor, 1f);
        var y = e.Item.Height / 2f;
        e.Graphics.DrawLine(pen, 10f, y, e.Item.Width - 10f, y);
    }

    private void RenderHeaderItem(Graphics g, ToolStripItem item)
    {
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var cardBg = IsDark ? Color.FromArgb(24, 24, 29) : Color.FromArgb(241, 245, 249);
        var cardBorder = IsDark ? Color.FromArgb(39, 39, 44) : Color.FromArgb(226, 232, 240);
        var cardRect = new RectangleF(2, 2, item.Width - 4, item.Height - 4);
        using var cardPath = RoundedRect(cardRect, 8f);
        using var cardBrush = new SolidBrush(cardBg);
        using var cardPen = new Pen(cardBorder, 1f);
        g.FillPath(cardBrush, cardPath);
        g.DrawPath(cardPen, cardPath);

        var badgeSize = Math.Min(32f, item.Height * 0.54f);
        var badgeRect = new RectangleF(item.Width - badgeSize - 12f, (item.Height - badgeSize) / 2f, badgeSize, badgeSize);
        using var badgePath = RoundedRect(badgeRect, 7f);
        using var badgeBrush = new SolidBrush(Color.FromArgb(29, 78, 216));
        g.FillPath(badgeBrush, badgePath);

        using var kPen = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var bx = badgeRect.X;
        var by = badgeRect.Y;
        var s = badgeSize / 28f;
        g.DrawLine(kPen, bx + 9f * s, by + 7f * s, bx + 9f * s, by + 19f * s);
        g.DrawLines(kPen, [new PointF(bx + 19f * s, by + 7.5f * s), new PointF(bx + 11.5f * s, by + 13f * s), new PointF(bx + 19f * s, by + 18.5f * s)]);
        using var railPen = new Pen(Color.FromArgb(56, 189, 248), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(railPen, bx + 7f * s, by + 22.5f * s, bx + 21f * s, by + 22.5f * s);

        var titleColor = IsDark ? Color.FromArgb(244, 244, 245) : Color.FromArgb(15, 23, 42);
        var subColor = IsDark ? Color.FromArgb(161, 161, 170) : Color.FromArgb(71, 85, 105);

        using var titleFont = new Font(item.Font.FontFamily, item.Font.Size, FontStyle.Bold);
        using var subFont = new Font(item.Font.FontFamily, Math.Max(7.5f, item.Font.Size - 1.2f), FontStyle.Regular);

        var rightEdge = (int)(item.Width - badgeSize - 22f);
        var rowHeight = (item.Height - 10) / 2;
        var titleRect = new Rectangle(12, 5, Math.Max(60, rightEdge - 12), rowHeight);
        TextRenderer.DrawText(g, KaroRailInfo.Name, titleFont, titleRect, titleColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        var dotColor = State switch
        {
            TrayVisualState.Alert => Color.FromArgb(239, 68, 68),
            TrayVisualState.Error => Color.FromArgb(245, 158, 11),
            TrayVisualState.Paused => Color.FromArgb(113, 113, 122),
            _ => Color.FromArgb(16, 185, 129)
        };

        var statusTop = 5 + rowHeight;
        var dotY = statusTop + (rowHeight - 7f) / 2f;
        var dotRect = new RectangleF(rightEdge - 7f, dotY, 7f, 7f);
        using var dotBrush = new SolidBrush(dotColor);
        g.FillEllipse(dotBrush, dotRect);

        var statusRect = new Rectangle(12, statusTop, Math.Max(40, rightEdge - 24), rowHeight);
        TextRenderer.DrawText(g, item.Text, subFont, statusRect, subColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    private void DrawGlyph(Graphics g, string? role, RectangleF r, Color color)
    {
        using var pen = new Pen(color, 1.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        switch (role)
        {
            case "open":
                g.DrawRectangle(pen, r.X + 1.5f, r.Y + 2.5f, r.Width - 3f, r.Height - 5f);
                g.DrawLine(pen, r.X + 1.5f, r.Y + 5.5f, r.Right - 1.5f, r.Y + 5.5f);
                break;

            case "toggle":
                if (State == TrayVisualState.Paused)
                {
                    g.DrawPolygon(pen,
                    [
                        new PointF(r.X + 4f, r.Y + 2.5f),
                        new PointF(r.Right - 3f, r.Y + r.Height / 2f),
                        new PointF(r.X + 4f, r.Bottom - 2.5f)
                    ]);
                }
                else
                {
                    g.DrawLine(pen, r.X + 4.5f, r.Y + 2.5f, r.X + 4.5f, r.Bottom - 2.5f);
                    g.DrawLine(pen, r.Right - 4.5f, r.Y + 2.5f, r.Right - 4.5f, r.Bottom - 2.5f);
                }
                break;

            case "silence":
                g.DrawArc(pen, r.X + 3f, r.Y + 2f, r.Width - 6f, r.Height - 6f, 180, 180);
                g.DrawLine(pen, r.X + 2f, r.Bottom - 4f, r.Right - 2f, r.Bottom - 4f);
                g.DrawLine(pen, r.X + 2f, r.Y + 2f, r.Right - 2f, r.Bottom - 2f);
                break;

            case "exit":
                g.DrawLine(pen, r.X + 3f, r.Y + 3f, r.Right - 3f, r.Bottom - 3f);
                g.DrawLine(pen, r.Right - 3f, r.Y + 3f, r.X + 3f, r.Bottom - 3f);
                break;
        }
    }

    private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class NoMarginColorTable : ProfessionalColorTable
    {
        public override Color ImageMarginGradientBegin => Color.Transparent;
        public override Color ImageMarginGradientMiddle => Color.Transparent;
        public override Color ImageMarginGradientEnd => Color.Transparent;
        public override Color MenuBorder => Color.Transparent;
        public override Color ToolStripDropDownBackground => Color.Transparent;
    }
}
