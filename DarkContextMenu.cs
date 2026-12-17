using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace FloatClipboard;

internal static class DarkMenuPalette
{
    public static readonly Color Bg = Color.FromArgb(0xC4, 0x17, 0x1D, 0x2C);
    public static readonly Color Border = Color.FromArgb(55, 255, 255, 255);
    public static readonly Color Hover = Color.FromArgb(46, 255, 255, 255);
    public static readonly Color Text = Color.FromArgb(0xF2, 0xF5, 0xFB);
    public static readonly Color DisabledText = Color.FromArgb(0x88, 0x90, 0xA2);
    public static readonly Color Separator = Color.FromArgb(28, 255, 255, 255);
    public static readonly Color Danger = Color.FromArgb(0xFF, 0x8E, 0x8E);
}

internal sealed class DarkMenuColorTable : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => DarkMenuPalette.Bg;
    public override Color MenuBorder => DarkMenuPalette.Border;
    public override Color MenuItemBorder => Color.Transparent;
    public override Color MenuItemSelected => DarkMenuPalette.Hover;
    public override Color MenuItemSelectedGradientBegin => DarkMenuPalette.Hover;
    public override Color MenuItemSelectedGradientEnd => DarkMenuPalette.Hover;
    public override Color MenuItemPressedGradientBegin => DarkMenuPalette.Hover;
    public override Color MenuItemPressedGradientEnd => DarkMenuPalette.Hover;
    public override Color ImageMarginGradientBegin => DarkMenuPalette.Bg;
    public override Color ImageMarginGradientMiddle => DarkMenuPalette.Bg;
    public override Color ImageMarginGradientEnd => DarkMenuPalette.Bg;
    public override Color SeparatorDark => DarkMenuPalette.Separator;
    public override Color SeparatorLight => DarkMenuPalette.Bg;
}

internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkMenuColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.Clear(Color.Transparent);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item is not ToolStripMenuItem item || !item.Selected || !item.Enabled) return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var rect = new Rectangle(2, 1, item.Width - 4, item.Height - 2);
        using var path = RoundedRect(rect, 6);
        using var brush = new SolidBrush(DarkMenuPalette.Hover);
        using var edge = new Pen(Color.FromArgb(44, 255, 255, 255));
        g.FillPath(brush, path);
        g.DrawPath(edge, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        Color color = !e.Item.Enabled
            ? DarkMenuPalette.DisabledText
            : e.Item.Selected ? Color.White : e.Item.ForeColor;

        var rect = e.TextRectangle;
        var textRect = new RectangleF(rect.X, rect.Y, rect.Width + 4, rect.Height);
        using var brush = new SolidBrush(color);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        g.DrawString(e.Text, e.TextFont, brush, textRect, sf);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        if (e.Vertical)
        {
            base.OnRenderSeparator(e);
            return;
        }
        int y = e.Item.Height / 2 + 1;
        using var pen = new Pen(DarkMenuPalette.Separator);
        e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(DarkMenuPalette.Border);
        var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        e.Graphics.DrawRectangle(pen, r);
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class DarkContextMenu : ContextMenuStrip
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private readonly Font menuFont = new("Microsoft YaHei UI", 9f, FontStyle.Regular);

    public DarkContextMenu()
    {
        Renderer = new DarkMenuRenderer();
        BackColor = Color.FromArgb(1, 0, 0);
        ForeColor = DarkMenuPalette.Text;
        ShowImageMargin = false;
        ShowCheckMargin = false;
        Font = menuFont;
        Padding = new Padding(6);
        DropShadowEnabled = true;
        AutoSize = true;
    }

    public ToolStripMenuItem AddItem(string text, EventHandler onClick, Color? foreColor = null)
    {
        var item = new ToolStripMenuItem(text)
        {
            Padding = new Padding(8, 5, 14, 5),
            ForeColor = foreColor ?? DarkMenuPalette.Text,
            BackColor = Color.Transparent,
        };
        item.Click += onClick;
        Items.Add(item);
        return item;
    }

    public void AddSeparator()
    {
        Items.Add(new ToolStripSeparator { Margin = new Padding(0, 3, 0, 3) });
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.Transparent);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        GlassEffects.EnableAcrylic(Handle, DarkMenuPalette.Bg);
        try
        {
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { /* ignore */ }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) menuFont.Dispose();
        base.Dispose(disposing);
    }
}
