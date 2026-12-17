using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FloatClipboard;

internal sealed class GlassButton : Control
{
    private bool hovered;
    private bool pressed;

    public GlassButton()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor
                 | ControlStyles.UserPaint
                 | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.Transparent;
        TabStop = false;
        Cursor = Cursors.Hand;
    }

    public Color NormalForeColor { get; set; } = Color.FromArgb(0xD8, 0xDF, 0xEE);
    public Color HoverForeColor { get; set; } = Color.White;
    public Color HoverBackColor { get; set; } = Color.FromArgb(40, 255, 255, 255);

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            pressed = true;
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        if (hovered || pressed)
        {
            var back = HoverBackColor;
            int alpha = Math.Min(255, back.A + (pressed ? 30 : 0));
            var rect = new Rectangle(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5));
            using var path = RoundedRect(rect, Math.Max(4, Math.Min(10, Height / 3)));
            using var fill = new SolidBrush(Color.FromArgb(alpha, back.R, back.G, back.B));
            using var border = new Pen(Color.FromArgb(46, 255, 255, 255));
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        using var brush = new SolidBrush(hovered ? HoverForeColor : NormalForeColor);
        g.DrawString(Text, Font, brush, ClientRectangle, sf);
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
