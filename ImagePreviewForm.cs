using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace FloatClipboard;

internal sealed class ImagePreviewForm : Form
{
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int CS_DROPSHADOW = 0x00020000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int MaxImageSize = 420;
    private const int Pad = 10;
    private const int CaptionHeight = 24;

    private static readonly Color GlassTint = Color.FromArgb(0xC0, 0x16, 0x1C, 0x2B);
    private static readonly Color BorderColor = Color.FromArgb(110, 255, 255, 255);
    private static readonly Color CaptionColor = Color.FromArgb(0xD6, 0xDF, 0xEE);

    private readonly Font captionFont = new("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
    private readonly SolidBrush captionBrush = new(CaptionColor);

    private Bitmap? preview;
    private string caption = "";
    private string previewMeta = "";
    private int lastDpi;

    public ImagePreviewForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(1, 0, 0);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
    }

    public string? CurrentKey { get; private set; }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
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

    public bool ShowImage(string path, string key, string title, Rectangle anchor, int dpi)
    {
        int pad = Scale(Pad, dpi);
        int capH = Scale(CaptionHeight, dpi);
        var wa = Screen.FromRectangle(anchor).WorkingArea;
        int maxW = Math.Min(Scale(MaxImageSize, dpi), Math.Max(1, wa.Width - pad * 2 - Scale(20, dpi)));
        int maxH = Math.Min(Scale(MaxImageSize, dpi), Math.Max(1, wa.Height - pad * 2 - capH - Scale(20, dpi)));

        if (CurrentKey != key || preview == null || lastDpi != dpi)
        {
            try
            {
                using var src = new Bitmap(path);
                float ratio = Math.Min(1f, Math.Min((float)maxW / src.Width, (float)maxH / src.Height));
                int w = Math.Max(1, (int)Math.Round(src.Width * ratio));
                int h = Math.Max(1, (int)Math.Round(src.Height * ratio));
                var scaled = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, w, h));
                }
                preview?.Dispose();
                preview = scaled;
                long fileBytes = 0;
                try { fileBytes = new FileInfo(path).Length; } catch { /* ignore */ }
                previewMeta = $"{src.Width} × {src.Height} · {FormatSize(fileBytes)}";
                CurrentKey = key;
                lastDpi = dpi;
            }
            catch
            {
                return false;
            }
        }

        if (preview == null) return false;

        caption = string.IsNullOrEmpty(title) ? $"图片 {previewMeta}" : $"{title} · {previewMeta}";
        ClientSize = new Size(preview.Width + pad * 2, preview.Height + pad * 2 + capH);
        PositionNear(anchor, wa, dpi);
        if (!Visible) Show();
        Invalidate();
        return true;
    }

    private void PositionNear(Rectangle anchor, Rectangle wa, int dpi)
    {
        int gap = Scale(10, dpi);
        int x = anchor.Right + gap;
        if (x + Width > wa.Right)
            x = anchor.Left - gap - Width;

        int maxX = Math.Max(wa.Left, wa.Right - Width);
        if (x > maxX) x = maxX;
        if (x < wa.Left) x = wa.Left;

        int y = Cursor.Position.Y - Height / 2;
        int maxY = Math.Max(wa.Top, wa.Bottom - Height);
        if (y > maxY) y = maxY;
        if (y < wa.Top) y = wa.Top;

        Location = new Point(x, y);
    }

    public void HidePreview()
    {
        CurrentKey = null;
        previewMeta = "";
        lastDpi = 0;
        if (preview != null)
        {
            preview.Dispose();
            preview = null;
        }
        if (Visible) Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (preview == null) return;

        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        int pad = Scale(Pad, lastDpi);
        int capH = Scale(CaptionHeight, lastDpi);

        var imgRect = new Rectangle(pad, pad, preview.Width, preview.Height);
        using (var clipPath = RoundedRect(imgRect, Scale(10, lastDpi)))
        {
            // 用纹理画刷填充圆角路径，边缘走抗锯齿；SetClip 是硬裁剪会产生阶梯锯齿
            using (var texture = new TextureBrush(preview, WrapMode.Clamp))
            {
                texture.TranslateTransform(imgRect.X, imgRect.Y);
                g.FillPath(texture, clipPath);
            }
            using var border = new Pen(BorderColor, Math.Max(1f, (float)(lastDpi / 96.0)));
            g.DrawPath(border, clipPath);
        }

        var capRect = new Rectangle(pad, imgRect.Bottom + Scale(4, lastDpi), ClientSize.Width - pad * 2, capH - Scale(4, lastDpi));
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        g.DrawString(caption, captionFont, captionBrush, capRect, sf);
    }

    private static int Scale(int v, int dpi) => (int)Math.Round(v * dpi / 96.0);

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = Math.Max(1, radius) * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.##} MB";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            preview?.Dispose();
            captionFont.Dispose();
            captionBrush.Dispose();
        }
        base.Dispose(disposing);
    }
}
