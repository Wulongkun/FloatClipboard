using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace FloatClipboard;

internal sealed class DragGhostForm : Form
{
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int CS_DROPSHADOW = 0x00020000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static readonly Color GlassTint = Color.FromArgb(0xE6, 0x1E, 0x25, 0x35);

    private Action<Graphics, Rectangle>? render;

    public DragGhostForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(1, 0, 0);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.Transparent);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        GlassEffects.EnableAcrylic(Handle, GlassTint);
        try
        {
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { /* ignore */ }
    }

    public void ShowFor(Action<Graphics, Rectangle> paint, int width, int height, Point cursor)
    {
        render = paint;
        if (ClientSize.Width != width || ClientSize.Height != height)
            ClientSize = new Size(width, height);
        FollowCursor(cursor);
        if (!Visible) Show();
        Invalidate();
    }

    public void FollowCursor(Point cursor)
    {
        var wa = Screen.FromPoint(cursor).WorkingArea;
        int x = cursor.X - Width / 2;
        int y = cursor.Y - Height / 2;
        int maxX = Math.Max(wa.Left, wa.Right - Width);
        int maxY = Math.Max(wa.Top, wa.Bottom - Height);
        if (x > maxX) x = maxX;
        if (x < wa.Left) x = wa.Left;
        if (y > maxY) y = maxY;
        if (y < wa.Top) y = wa.Top;
        Location = new Point(x, y);
    }

    public void HideGhost()
    {
        render = null;
        if (Visible) Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (render == null) return;

        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float scale = DeviceDpi / 96f;
        using (var sheen = new LinearGradientBrush(
                   ClientRectangle,
                   Color.FromArgb(34, 255, 255, 255),
                   Color.FromArgb(4, 255, 255, 255),
                   90f))
        {
            g.FillRectangle(sheen, ClientRectangle);
        }
        using (var path = RoundedRect(new RectangleF(1, 1, ClientSize.Width - 2, ClientSize.Height - 2), 8 * scale))
        using (var pen = new Pen(Color.FromArgb(0xC0, 0x9C, 0xC7, 0xFF), Math.Max(1f, 1.4f * scale)))
        {
            g.DrawPath(pen, path);
        }

        render(g, ClientRectangle);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
