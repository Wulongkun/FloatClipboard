using System.Collections.Specialized;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FloatClipboard;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}

internal enum ClipKind
{
    Text,
    Image,
    Files,
}

internal sealed class ClipEntry
{
    public ClipKind Kind { get; set; } = ClipKind.Text;
    public string Text { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
    public string? ImageFile { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public long ImageBytes { get; set; }
    public string? ImageHash { get; set; }
    public List<string>? Paths { get; set; }

    public string Signature() => Kind switch
    {
        ClipKind.Image => "I:" + (ImageHash ?? ""),
        ClipKind.Files => "F:" + string.Join("\n", Paths ?? new List<string>()),
        _ => "T:" + Text,
    };
}

internal sealed class AppState
{
    public List<ClipEntry> Items { get; set; } = new();
    public int? X { get; set; }
    public int? Y { get; set; }
}

internal sealed class BufferedListBox : ListBox
{
    public BufferedListBox()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }
}

internal sealed class MainForm : Form
{
    // ---------- Win32 ----------
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int HOTKEY_BASE = 0x4000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int CS_DROPSHADOW = 0x00020000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_V = 0x56;

    // ---------- 常量 ----------
    private const int MaxItems = 60;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff",
    };

    private static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FloatClipboard");
    private static readonly string DataFile = Path.Combine(DataDir, "data.json");
    private static readonly string ImagesDir = Path.Combine(DataDir, "images");

    private static readonly Color GlassTint = Color.FromArgb(0xB0, 0x17, 0x1D, 0x2D);
    private static readonly Color TextColor = Color.FromArgb(0xF2, 0xF5, 0xFB);
    private static readonly Color DimColor = Color.FromArgb(0xB4, 0xBE, 0xD2);
    private static readonly Color LineColor = Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);
    private static readonly Color HeaderButtonColor = Color.FromArgb(0xD8, 0xDF, 0xEE);

    // ---------- 状态 ----------
    private readonly List<ClipEntry> items = new();
    private int? savedX, savedY;

    private Panel header = null!;
    private GlassButton clearBtn = null!;
    private GlassButton closeBtn = null!;
    private string countText = "";
    private BufferedListBox listBox = null!;
    private System.Windows.Forms.Timer refreshTimer = null!;
    private System.Windows.Forms.Timer previewTimer = null!;
    private ImagePreviewForm? previewWindow;
    private DragGhostForm? dragGhost;
    private int pendingPreview = -1;
    private NotifyIcon? trayIcon;
    private DarkContextMenu? trayMenu;
    private Icon? trayAppIcon;
    private bool exiting;

    private Font textFont = null!, timeFont = null!, titleFont = null!, symbolFont = null!, buttonFont = null!;
    private readonly SolidBrush textBrush = new(TextColor);
    private readonly SolidBrush timeBrush = new(DimColor);
    private readonly SolidBrush deleteBrush = new(DimColor);
    private readonly SolidBrush thumbBgBrush = new(Color.FromArgb(26, 255, 255, 255));
    private readonly Pen linePen = new(LineColor);
    private readonly Dictionary<string, Bitmap> thumbs = new();

    private int hoverIndex = -1;
    private int deleteHover = -1;

    private bool itemPointerDown;
    private Point itemDownPoint;
    private int itemDownIndex = -1;
    private bool itemDragging;
    private int dragItemIndex = -1;
    private int dragInsertIndex = -1;
    private bool suppressNextClick;

    private bool dragging;
    private Point dragOffset;

    private string? ignoreSig;
    private DateTime ignoreTime;
    private DateTime suppressClipboardUntil;

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public MainForm()
    {
        Text = "悬浮剪贴板";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(1, 0, 0);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(340, 480);

        LoadState();
        BuildUi();
    }

    // ---------- 窗口样式：不抢焦点 + 置顶工具窗 ----------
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
        AddClipboardFormatListener(Handle);

        // 监听注册时系统会立即投递一次当前剪贴板状态，避免把已有条目误当成新复制而置顶
        suppressClipboardUntil = DateTime.UtcNow.AddMilliseconds(500);
        try
        {
            var current = ReadClipboard();
            if (current != null)
            {
                ignoreSig = current.Signature;
                ignoreTime = DateTime.UtcNow;
            }
        }
        catch { /* ignore */ }

        // Ctrl+1 ~ Ctrl+9 全局热键：粘贴前 9 条
        for (int i = 0; i < 9; i++)
            RegisterHotKey(Handle, HOTKEY_BASE + i, MOD_CONTROL | MOD_NOREPEAT, (uint)('1' + i));

        // Win11 圆角窗口（旧系统上会静默失败）
        try
        {
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { /* ignore */ }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        for (int i = 0; i < 9; i++)
            UnregisterHotKey(Handle, HOTKEY_BASE + i);
        RemoveClipboardFormatListener(Handle);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_CLIPBOARDUPDATE)
        {
            OnClipboardChanged();
        }
        else if (m.Msg == WM_HOTKEY)
        {
            int idx = m.WParam.ToInt32() - HOTKEY_BASE;
            if (idx >= 0 && idx < 9 && idx < items.Count)
                PasteAt(idx);
        }
        base.WndProc(ref m);
    }

    // ---------- 界面搭建 ----------
    private void BuildUi()
    {
        textFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        timeFont = new Font("Microsoft YaHei UI", 7.5f, FontStyle.Regular);
        titleFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        symbolFont = new Font("Segoe UI Symbol", 9f, FontStyle.Regular);
        buttonFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);

        header = new Panel
        {
            Dock = DockStyle.Top,
            BackColor = Color.Transparent,
        };
        header.Paint += Header_Paint;

        clearBtn = MakeHeaderButton("清空", buttonFont);
        clearBtn.Click += (_, _) => ClearAll();

        closeBtn = MakeHeaderButton("✕", symbolFont);
        closeBtn.HoverBackColor = Color.FromArgb(125, 0xE8, 0x4A, 0x4A);
        closeBtn.HoverForeColor = Color.White;
        closeBtn.Click += (_, _) => Close();

        header.Controls.Add(clearBtn);
        header.Controls.Add(closeBtn);

        // 拖动窗口（标题栏可拖）
        header.Cursor = Cursors.SizeAll;
        header.MouseDown += DragStart;
        header.MouseMove += DragMove;
        header.MouseUp += DragEnd;

        listBox = new BufferedListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(1, 0, 0),
            ForeColor = TextColor,
            DrawMode = DrawMode.OwnerDrawFixed,
            SelectionMode = SelectionMode.None,
            IntegralHeight = false,
            TabStop = false,
            Cursor = Cursors.Hand,
        };
        listBox.DrawItem += ListBox_DrawItem;
        listBox.MouseMove += ListBox_MouseMove;
        listBox.MouseLeave += ListBox_MouseLeave;
        listBox.MouseClick += ListBox_MouseClick;
        listBox.MouseDown += ListBox_MouseDown;
        listBox.MouseUp += ListBox_MouseUp;
        listBox.MouseWheel += ListBox_MouseWheel;
        listBox.MouseCaptureChanged += ListBox_MouseCaptureChanged;

        Controls.Add(listBox);
        Controls.Add(header);

        refreshTimer = new System.Windows.Forms.Timer { Interval = 30_000 };
        refreshTimer.Tick += (_, _) =>
        {
            if (listBox.Visible) listBox.Invalidate();
        };

        previewTimer = new System.Windows.Forms.Timer { Interval = 220 };
        previewTimer.Tick += (_, _) => ShowPendingPreview();
    }

    private GlassButton MakeHeaderButton(string text, Font font)
    {
        return new GlassButton
        {
            Text = text,
            Font = font,
            NormalForeColor = HeaderButtonColor,
            HoverForeColor = Color.White,
            HoverBackColor = Color.FromArgb(38, 255, 255, 255),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
    }

    private void Header_Paint(object? sender, PaintEventArgs e)
    {
        var b = header.ClientRectangle;
        if (b.Width <= 0 || b.Height <= 0) return;

        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        using (var sheen = new LinearGradientBrush(
                   new Rectangle(0, 0, b.Width, b.Height),
                   Color.FromArgb(32, 255, 255, 255),
                   Color.FromArgb(4, 255, 255, 255),
                   90f))
        {
            g.FillRectangle(sheen, b);
        }

        using (var titleSf = new StringFormat
               {
                   LineAlignment = StringAlignment.Center,
                   FormatFlags = StringFormatFlags.NoWrap,
               })
        {
            g.DrawString("剪贴板", titleFont, textBrush,
                new RectangleF(S(12), 0, b.Width, b.Height), titleSf);
        }

        if (!string.IsNullOrEmpty(countText))
        {
            int right = clearBtn.Left - S(2);
            var countRect = new Rectangle(right - S(48), 0, S(48), b.Height);
            using var countSf = new StringFormat
            {
                Alignment = StringAlignment.Far,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
            };
            g.DrawString(countText, timeFont, timeBrush, countRect, countSf);
        }

        using var pen = new Pen(Color.FromArgb(34, 255, 255, 255));
        g.DrawLine(pen, 0, b.Height - 1, b.Width, b.Height - 1);
    }

    private void ApplyMetrics()
    {
        int W = S(340);
        int H = S(480);
        if (ClientSize.Width != W || ClientSize.Height != H)
            ClientSize = new Size(W, H);

        int headerH = S(38);
        header.Height = headerH;

        int btnH = S(30);
        int btnY = (headerH - btnH) / 2;

        closeBtn.Size = new Size(S(36), btnH);
        closeBtn.Location = new Point(ClientSize.Width - S(36) - S(4), btnY);

        clearBtn.Size = new Size(S(46), btnH);
        clearBtn.Location = new Point(closeBtn.Left - S(46) - S(2), btnY);

        listBox.ItemHeight = S(64);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyMetrics();

        var vs = SystemInformation.VirtualScreen;
        bool valid = savedX is int x && savedY is int y
                     && x >= vs.Left - S(200) && x < vs.Right - S(80)
                     && y >= vs.Top - 10 && y < vs.Bottom - S(80);
        if (valid)
        {
            Location = new Point(savedX!.Value, savedY!.Value);
        }
        else
        {
            var wa = Screen.PrimaryScreen!.WorkingArea;
            Location = new Point(wa.Right - Width - S(24), wa.Top + S(80));
        }

        RefreshList();
        refreshTimer.Start();
        SetupTrayIcon();
    }

    private void SetupTrayIcon()
    {
        if (trayIcon != null) return;

        trayAppIcon = CreateTrayIcon();
        Icon = trayAppIcon;

        trayMenu = new DarkContextMenu();
        trayMenu.AddItem("显示 / 隐藏", (_, _) => ToggleVisibility());
        trayMenu.AddItem("清空记录", (_, _) =>
        {
            ClearAll();
            if (Visible) listBox.Invalidate();
        });
        trayMenu.AddSeparator();
        trayMenu.AddItem("退出", (_, _) => ExitApp(), DarkMenuPalette.Danger);

        trayIcon = new NotifyIcon
        {
            Icon = trayAppIcon,
            Text = "悬浮剪贴板",
            Visible = true,
            ContextMenuStrip = trayMenu,
        };
        trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ToggleVisibility();
        };
    }

    private void ToggleVisibility()
    {
        if (Visible)
        {
            CancelPreview();
            SaveState();
            Hide();
        }
        else
        {
            Show();
            TopMost = true;
        }
    }

    private void ExitApp()
    {
        exiting = true;
        if (trayIcon != null) trayIcon.Visible = false;
        Close();
    }

    private static Icon CreateTrayIcon()
    {
        const int size = 64;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            // 渐变圆角底
            using (var bgBrush = new LinearGradientBrush(
                       new Rectangle(0, 0, size, size),
                       Color.FromArgb(0x5D, 0x9B, 0xFF),
                       Color.FromArgb(0x2B, 0x55, 0xD9),
                       45f))
            using (var bgPath = RoundedRect(new Rectangle(3, 3, size - 6, size - 6), 16))
            {
                g.FillPath(bgBrush, bgPath);
            }

            // 剪贴板阴影
            using (var shadow = new SolidBrush(Color.FromArgb(70, 20, 40, 110)))
            {
                using var sp1 = RoundedRect(new Rectangle(17, 22, 34, 36), 8);
                g.FillPath(shadow, sp1);
                using var sp2 = RoundedRect(new Rectangle(26, 13, 16, 15), 6);
                g.FillPath(shadow, sp2);
            }

            // 剪贴板主体
            using (var white = new SolidBrush(Color.White))
            {
                using var boardPath = RoundedRect(new Rectangle(15, 20, 34, 36), 8);
                g.FillPath(white, boardPath);
                using var clipPath = RoundedRect(new Rectangle(24, 11, 16, 15), 6);
                g.FillPath(white, clipPath);
            }

            // 夹子镂空
            using (var notch = new SolidBrush(Color.FromArgb(0x43, 0x7D, 0xF0)))
            using (var notchPath = RoundedRect(new Rectangle(28, 16, 8, 4), 2))
            {
                g.FillPath(notch, notchPath);
            }

            // 文本线条
            using (var line = new Pen(Color.FromArgb(0x3F, 0x78, 0xEF), 3.5f))
            {
                line.StartCap = LineCap.Round;
                line.EndCap = LineCap.Round;
                g.DrawLine(line, 22, 32, 42, 32);
                g.DrawLine(line, 22, 41, 37, 41);
            }
        }

        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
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

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyMetrics();
        DisposeAllThumbs();
        CancelPreview();
        listBox.Invalidate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            // 关闭按钮只隐藏到托盘，真正退出走托盘菜单
            e.Cancel = true;
            CancelPreview();
            SaveState();
            Hide();
            return;
        }
        CancelPreview();
        SaveState();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refreshTimer?.Dispose();
            previewTimer?.Dispose();
            previewWindow?.Dispose();
            dragGhost?.Dispose();
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
            }
            trayMenu?.Dispose();
            trayAppIcon?.Dispose();
            textFont?.Dispose();
            timeFont?.Dispose();
            titleFont?.Dispose();
            symbolFont?.Dispose();
            buttonFont?.Dispose();
            textBrush.Dispose();
            timeBrush.Dispose();
            deleteBrush.Dispose();
            thumbBgBrush.Dispose();
            linePen.Dispose();
            DisposeAllThumbs();
        }
        base.Dispose(disposing);
    }

    // ---------- 拖动 ----------
    private void DragStart(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        dragOffset = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
        if (sender is Control c) c.Capture = true;
    }

    private void DragMove(object? sender, MouseEventArgs e)
    {
        if (!dragging) return;
        if ((Control.MouseButtons & MouseButtons.Left) == 0)
        {
            dragging = false;
            if (sender is Control c) c.Capture = false;
            SaveState();
            return;
        }
        Location = new Point(Cursor.Position.X - dragOffset.X, Cursor.Position.Y - dragOffset.Y);
    }

    private void DragEnd(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !dragging) return;
        if (sender is Control c) c.Capture = false;
        dragging = false;
        SaveState();
    }

    // ---------- 剪贴板监听 ----------
    private sealed class ClipPayload
    {
        public ClipKind Kind { get; init; }
        public string Text { get; init; } = "";
        public List<string>? Paths { get; init; }
        public byte[]? PngBytes { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public string Hash { get; init; } = "";

        public string Signature => Kind switch
        {
            ClipKind.Image => "I:" + Hash,
            ClipKind.Files => "F:" + string.Join("\n", Paths ?? new List<string>()),
            _ => "T:" + Text,
        };
    }

    private async void OnClipboardChanged()
    {
        ClipPayload? payload = null;
        for (int i = 0; i < 6; i++)
        {
            try
            {
                payload = ReadClipboard();
                break;
            }
            catch (ExternalException)
            {
                await Task.Delay(50);
            }
        }

        if (payload == null) return;
        if (DateTime.UtcNow < suppressClipboardUntil) return;

        // 忽略自己写入剪贴板触发的事件（写回剪贴板可能连续触发多次通知；
        // 图片经过剪贴板往返后哈希可能变化，短时间同类型也忽略）
        if (ignoreSig != null)
        {
            double elapsed = (DateTime.UtcNow - ignoreTime).TotalMilliseconds;
            if (elapsed >= 2000)
            {
                ignoreSig = null;
            }
            else
            {
                bool sameSig = payload.Signature == ignoreSig;
                bool sameKind = payload.Signature.Length > 0 && ignoreSig.Length > 0
                                && payload.Signature[0] == ignoreSig[0];
                if (sameSig || (sameKind && elapsed < 700))
                    return;
            }
        }

        switch (payload.Kind)
        {
            case ClipKind.Files:
                AddFiles(payload.Paths!);
                break;
            case ClipKind.Image:
                AddImage(payload);
                break;
            default:
                AddEntry(payload.Text);
                break;
        }
    }

    private static ClipPayload? ReadClipboard()
    {
        if (Clipboard.ContainsFileDropList())
        {
            var paths = new List<string>();
            foreach (string? p in Clipboard.GetFileDropList())
                if (!string.IsNullOrEmpty(p)) paths.Add(p);
            if (paths.Count > 0)
                return new ClipPayload { Kind = ClipKind.Files, Paths = paths };
        }

        if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
        {
            string text = Clipboard.GetText(TextDataFormat.UnicodeText);
            if (!string.IsNullOrWhiteSpace(text))
                return new ClipPayload { Kind = ClipKind.Text, Text = text };
        }

        if (Clipboard.ContainsImage())
        {
            using var img = Clipboard.GetImage();
            if (img != null && img.Width > 0 && img.Height > 0)
            {
                byte[] png;
                using (var ms = new MemoryStream())
                {
                    img.Save(ms, ImageFormat.Png);
                    png = ms.ToArray();
                }
                using var bmp = new Bitmap(img);
                return new ClipPayload
                {
                    Kind = ClipKind.Image,
                    PngBytes = png,
                    Width = img.Width,
                    Height = img.Height,
                    Hash = HashImage(bmp),
                };
            }
        }

        return null;
    }

    private static string HashImage(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        using var norm = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(norm))
            g.DrawImage(bmp, new Rectangle(0, 0, w, h));

        var rect = new Rectangle(0, 0, w, h);
        var data = norm.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] pixels = new byte[stride * h];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

            using var sha = SHA256.Create();
            byte[] hdr = BitConverter.GetBytes(w).Concat(BitConverter.GetBytes(h)).ToArray();
            sha.TransformBlock(hdr, 0, hdr.Length, null, 0);
            sha.TransformBlock(pixels, 0, pixels.Length, null, 0);
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!);
        }
        finally
        {
            norm.UnlockBits(data);
        }
    }

    private void AddEntry(string text)
    {
        int existing = items.FindIndex(x => x.Kind == ClipKind.Text && x.Text == text);
        if (existing >= 0) items.RemoveAt(existing);

        items.Insert(0, new ClipEntry { Kind = ClipKind.Text, Text = text, Time = DateTime.Now });
        TrimToMax();
        SaveState();
        RefreshList();
    }

    private void AddFiles(List<string> paths)
    {
        int existing = items.FindIndex(x => x.Kind == ClipKind.Files && PathsEqual(x.Paths, paths));
        if (existing >= 0) items.RemoveAt(existing);

        items.Insert(0, new ClipEntry { Kind = ClipKind.Files, Paths = new List<string>(paths), Time = DateTime.Now });
        TrimToMax();
        SaveState();
        RefreshList();
    }

    private void AddImage(ClipPayload p)
    {
        int existing = items.FindIndex(x => x.Kind == ClipKind.Image && x.ImageHash == p.Hash);
        string? fileName = existing >= 0 ? items[existing].ImageFile : null;
        if (string.IsNullOrEmpty(fileName) || !File.Exists(Path.Combine(ImagesDir, fileName)))
            fileName = SaveImageFile(p.PngBytes!);
        if (fileName == null) return;

        if (existing >= 0) items.RemoveAt(existing);

        items.Insert(0, new ClipEntry
        {
            Kind = ClipKind.Image,
            Time = DateTime.Now,
            ImageFile = fileName,
            ImageWidth = p.Width,
            ImageHeight = p.Height,
            ImageBytes = p.PngBytes!.Length,
            ImageHash = p.Hash,
        });
        TrimToMax();
        SaveState();
        RefreshList();
    }

    private static string? SaveImageFile(byte[] png)
    {
        try
        {
            Directory.CreateDirectory(ImagesDir);
            string fileName = Guid.NewGuid().ToString("N") + ".png";
            File.WriteAllBytes(Path.Combine(ImagesDir, fileName), png);
            return fileName;
        }
        catch
        {
            return null;
        }
    }

    private static bool PathsEqual(List<string>? a, List<string> b)
    {
        if (a == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private void TrimToMax()
    {
        while (items.Count > MaxItems)
        {
            var last = items[^1];
            items.RemoveAt(items.Count - 1);
            DeleteImageAsset(last);
        }
    }

    private async Task<bool> SetClipboardFor(ClipEntry entry)
    {
        if (entry.Kind == ClipKind.Image)
        {
            if (string.IsNullOrEmpty(entry.ImageFile)) return false;
            string path = Path.Combine(ImagesDir, entry.ImageFile);
            if (!File.Exists(path)) return false;
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    using var img = new Bitmap(path);
                    Clipboard.SetImage(img);
                    return true;
                }
                catch (ExternalException)
                {
                    await Task.Delay(40);
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        if (entry.Kind == ClipKind.Files)
        {
            var sc = new StringCollection();
            if (entry.Paths != null)
                foreach (var p in entry.Paths)
                    if (File.Exists(p) || Directory.Exists(p)) sc.Add(p);
            if (sc.Count == 0) return false;

            for (int i = 0; i < 6; i++)
            {
                try
                {
                    Clipboard.SetFileDropList(sc);
                    return true;
                }
                catch (ExternalException)
                {
                    await Task.Delay(40);
                }
            }
            return false;
        }

        for (int i = 0; i < 6; i++)
        {
            try
            {
                Clipboard.SetDataObject(entry.Text, true);
                return true;
            }
            catch (ExternalException)
            {
                await Task.Delay(40);
            }
        }
        return false;
    }

    // ---------- 点击：粘贴 / 删除 ----------
    private async void PasteAt(int idx)
    {
        if (idx < 0 || idx >= items.Count) return;
        var entry = items[idx];

        // 先打标记，避免自己的剪贴板写入被当成新复制
        ignoreSig = entry.Signature();
        ignoreTime = DateTime.UtcNow;

        if (!await SetClipboardFor(entry)) return;

        // 窗口是 WS_EX_NOACTIVATE，前台焦点仍在目标程序，直接向它发送 Ctrl+V
        await Task.Delay(30);
        SendCtrlV();
    }

    private async void CopyOnly(int idx)
    {
        if (idx < 0 || idx >= items.Count) return;
        var entry = items[idx];
        ignoreSig = entry.Signature();
        ignoreTime = DateTime.UtcNow;
        await SetClipboardFor(entry);
    }

    private void DeleteAt(int idx)
    {
        if (idx < 0 || idx >= items.Count) return;
        var entry = items[idx];
        items.RemoveAt(idx);
        DeleteImageAsset(entry);
        SaveState();
        RefreshList();
    }

    private void ClearAll()
    {
        if (items.Count == 0) return;
        foreach (var it in items) DeleteImageAsset(it);
        items.Clear();
        SaveState();
        RefreshList();
    }

    private void DeleteImageAsset(ClipEntry entry)
    {
        if (entry.Kind != ClipKind.Image || string.IsNullOrEmpty(entry.ImageFile)) return;
        string path = Path.Combine(ImagesDir, entry.ImageFile);
        DisposeThumb(path);
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { /* 文件被占用或已删除时忽略 */ }
    }

    private static void SendCtrlV()
    {
        bool ctrlHeld = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        if (ctrlHeld)
        {
            // 用户仍按着真实 Ctrl（Ctrl+数字热键触发）：只发送 V，
            // 避免伪造的 Ctrl 抬起让系统误以为 Ctrl 已松开而影响后续热键
            var inputs = new INPUT[2];
            inputs[0] = KeyInput(VK_V, 0);
            inputs[1] = KeyInput(VK_V, KEYEVENTF_KEYUP);
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            return;
        }

        var full = new INPUT[4];
        full[0] = KeyInput(VK_CONTROL, 0);
        full[1] = KeyInput(VK_V, 0);
        full[2] = KeyInput(VK_V, KEYEVENTF_KEYUP);
        full[3] = KeyInput(VK_CONTROL, KEYEVENTF_KEYUP);
        SendInput((uint)full.Length, full, Marshal.SizeOf<INPUT>());
    }

    private static INPUT KeyInput(ushort vk, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } },
    };

    // ---------- 列表绘制与交互 ----------
    private void RefreshList()
    {
        CancelPreview();
        if (itemDragging)
        {
            itemDragging = false;
            dragGhost?.HideGhost();
            if (listBox.Capture) listBox.Capture = false;
            listBox.Cursor = Cursors.Hand;
            dragItemIndex = -1;
            dragInsertIndex = -1;
            itemPointerDown = false;
            itemDownIndex = -1;
        }
        listBox.BeginUpdate();
        listBox.Items.Clear();
        foreach (var it in items) listBox.Items.Add(it.Text);
        listBox.EndUpdate();

        hoverIndex = -1;
        deleteHover = -1;
        countText = items.Count == 0 ? "" : items.Count.ToString();
        if (header.Visible) header.Invalidate();
        listBox.Invalidate();
    }

    private void ListBox_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= items.Count) return;

        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var b = e.Bounds;

        // 拖动过程中把列表渲染成“其他条目让位 + 虚线占位槽”的虚拟顺序
        int dragSlot = -1;
        if (itemDragging)
        {
            dragSlot = dragInsertIndex > dragItemIndex ? dragInsertIndex - 1 : dragInsertIndex;
            dragSlot = Math.Clamp(dragSlot, 0, items.Count - 1);
        }

        if (itemDragging && e.Index == dragSlot)
        {
            var slotRect = new Rectangle(b.Left + S(8), b.Top + S(5), b.Width - S(16), b.Height - S(10));
            using (var path = RoundedRect(slotRect, S(10)))
            using (var fill = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            using (var pen = new Pen(Color.FromArgb(190, 0x9C, 0xC7, 0xFF), (float)Math.Max(1.0, 1.5 * DeviceDpi / 96.0))
                   {
                       DashStyle = DashStyle.Dash,
                   })
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            return;
        }

        int actualIndex = e.Index;
        if (itemDragging)
        {
            int remIndex = e.Index < dragSlot ? e.Index : e.Index - 1;
            actualIndex = remIndex < dragItemIndex ? remIndex : remIndex + 1;
        }

        bool hover = e.Index == hoverIndex && !itemDragging;
        if (hover)
        {
            var pill = new Rectangle(
                b.Left + S(6), b.Top + S(3),
                Math.Max(1, b.Width - S(12)), Math.Max(1, b.Height - S(6)));
            using var pillPath = RoundedRect(pill, S(11));
            using (var sheen = new LinearGradientBrush(
                       new Rectangle(pill.X, pill.Y, Math.Max(1, pill.Width), Math.Max(1, pill.Height)),
                       Color.FromArgb(56, 255, 255, 255),
                       Color.FromArgb(18, 255, 255, 255),
                       90f))
            {
                g.FillPath(sheen, pillPath);
            }
            using var edge = new Pen(Color.FromArgb(58, 255, 255, 255), Math.Max(1f, (float)(DeviceDpi / 96.0)));
            g.DrawPath(edge, pillPath);
        }
        g.DrawLine(linePen, b.Left + S(16), b.Bottom - 1, b.Right - S(16), b.Bottom - 1);

        var item = items[actualIndex];
        int delW = itemDragging ? 0 : S(34);
        int hintW = !itemDragging && e.Index < 9 ? S(20) : 0;
        int contentLeft = b.Left + S(12);
        int contentRight = b.Right - delW - hintW - S(4);

        bool hasThumb = TryGetPreviewImage(item, out string thumbPath);
        if (hasThumb)
        {
            int thumbSize = S(50);
            var thumbRect = new Rectangle(contentLeft, b.Top + S(7), thumbSize, thumbSize);
            g.FillRectangle(thumbBgBrush, thumbRect);
            var thumb = GetThumb(thumbPath);
            if (thumb != null)
            {
                var oldInterp = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(thumb, thumbRect);
                g.InterpolationMode = oldInterp;
            }
            g.DrawRectangle(linePen, thumbRect);

            int textLeft = thumbRect.Right + S(10);
            var titleRect = new Rectangle(textLeft, b.Top + S(10), contentRight - textLeft, S(22));
            string title = item.Kind == ClipKind.Image
                ? $"图片 {item.ImageWidth} × {item.ImageHeight}"
                : Normalize(string.Join("、", (item.Paths ?? new List<string>()).Select(FileDisplayName)));
            using (var sf = new StringFormat(StringFormatFlags.NoWrap)
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                   })
            {
                g.DrawString(title, textFont, textBrush, titleRect, sf);
            }

            var timeRect = new Rectangle(textLeft, b.Top + b.Height - S(22), contentRight - textLeft, S(16));
            string meta = item.Kind == ClipKind.Image
                ? (item.ImageBytes > 0
                    ? $"{FormatSize(item.ImageBytes)} · {FormatTime(item.Time)}"
                    : FormatTime(item.Time))
                : $"{(item.Paths?.Count ?? 0)} 个文件 · {FormatTime(item.Time)}";
            using (var sf = new StringFormat(StringFormatFlags.NoWrap)
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                   })
            {
                g.DrawString(meta, timeFont, timeBrush, timeRect, sf);
            }
        }
        else
        {
            // 文本预览：换行/连续空白压成单个空格，最多两行，末尾省略号
            var textRect = new Rectangle(
                contentLeft, b.Top + S(7),
                b.Width - S(12) - delW - hintW - S(4),
                b.Height - S(27));

            string preview = item.Kind == ClipKind.Files
                ? Normalize(string.Join("、", (item.Paths ?? new List<string>()).Select(FileDisplayName)))
                : Normalize(item.Text);

            using (var sf = new StringFormat
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                       FormatFlags = StringFormatFlags.LineLimit,
                   })
            {
                g.DrawString(preview, textFont, textBrush, textRect, sf);
            }

            // 时间
            var timeRect = new Rectangle(
                contentLeft, b.Top + b.Height - S(22),
                b.Width - delW - hintW - S(16), S(16));
            string meta = item.Kind == ClipKind.Files
                ? $"{(item.Paths?.Count ?? 0)} 个文件 · {FormatTime(item.Time)}"
                : FormatTime(item.Time);
            using (var sf = new StringFormat(StringFormatFlags.NoWrap)
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                   })
            {
                g.DrawString(meta, timeFont, timeBrush, timeRect, sf);
            }
        }

        if (!itemDragging)
        {
            // 快捷键数字提示
            if (hintW > 0)
            {
                var hintRect = new Rectangle(b.Right - delW - hintW, b.Top, hintW, b.Height);
                using var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                };
                g.DrawString((e.Index + 1).ToString(), timeFont, timeBrush, hintRect, sf);
            }

            if (e.Index == deleteHover)
            {
                var delPill = new Rectangle(
                    b.Right - delW + S(3), b.Top + S(14),
                    Math.Max(1, delW - S(6)), Math.Max(1, b.Height - S(28)));
                using var dp = RoundedRect(delPill, S(9));
                using var rb = new SolidBrush(Color.FromArgb(85, 0xE8, 0x4A, 0x4A));
                using var rp = new Pen(Color.FromArgb(90, 255, 190, 190));
                g.FillPath(rb, dp);
                g.DrawPath(rp, dp);
            }

            // 删除按钮
            var delRect = new Rectangle(b.Right - delW, b.Top, delW, b.Height);
            using var dsf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            g.DrawString("✕", symbolFont, e.Index == deleteHover ? textBrush : deleteBrush, delRect, dsf);
        }
    }

    private void RenderGhostContent(Graphics g, ClipEntry item, Rectangle b)
    {
        int contentLeft = b.Left + S(14);
        int contentRight = b.Right - S(14);
        bool hasThumb = TryGetPreviewImage(item, out string thumbPath);
        if (hasThumb)
        {
            int thumbSize = S(50);
            var thumbRect = new Rectangle(contentLeft, b.Top + S(7), thumbSize, thumbSize);
            g.FillRectangle(thumbBgBrush, thumbRect);
            var thumb = GetThumb(thumbPath);
            if (thumb != null)
            {
                var oldInterp = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(thumb, thumbRect);
                g.InterpolationMode = oldInterp;
            }
            g.DrawRectangle(linePen, thumbRect);

            int textLeft = thumbRect.Right + S(10);
            var titleRect = new Rectangle(textLeft, b.Top + S(9), contentRight - textLeft, S(22));
            string title = item.Kind == ClipKind.Image
                ? $"图片 {item.ImageWidth} × {item.ImageHeight}"
                : Normalize(string.Join("、", (item.Paths ?? new List<string>()).Select(FileDisplayName)));
            using (var sf = new StringFormat(StringFormatFlags.NoWrap)
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                   })
            {
                g.DrawString(title, textFont, textBrush, titleRect, sf);
            }

            var timeRect = new Rectangle(textLeft, b.Top + b.Height - S(22), contentRight - textLeft, S(16));
            string meta = item.Kind == ClipKind.Image
                ? (item.ImageBytes > 0
                    ? $"{FormatSize(item.ImageBytes)} · {FormatTime(item.Time)}"
                    : FormatTime(item.Time))
                : $"{(item.Paths?.Count ?? 0)} 个文件 · {FormatTime(item.Time)}";
            using (var sf = new StringFormat(StringFormatFlags.NoWrap)
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                   })
            {
                g.DrawString(meta, timeFont, timeBrush, timeRect, sf);
            }
        }
        else
        {
            var textRect = new Rectangle(contentLeft, b.Top + S(7), contentRight - contentLeft, b.Height - S(27));
            string preview = item.Kind == ClipKind.Files
                ? Normalize(string.Join("、", (item.Paths ?? new List<string>()).Select(FileDisplayName)))
                : Normalize(item.Text);
            using (var sf = new StringFormat
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                       FormatFlags = StringFormatFlags.LineLimit,
                   })
            {
                g.DrawString(preview, textFont, textBrush, textRect, sf);
            }

            var timeRect = new Rectangle(contentLeft, b.Top + b.Height - S(22), contentRight - contentLeft, S(16));
            string meta = item.Kind == ClipKind.Files
                ? $"{(item.Paths?.Count ?? 0)} 个文件 · {FormatTime(item.Time)}"
                : FormatTime(item.Time);
            using (var sf = new StringFormat(StringFormatFlags.NoWrap)
                   {
                       Trimming = StringTrimming.EllipsisCharacter,
                   })
            {
                g.DrawString(meta, timeFont, timeBrush, timeRect, sf);
            }
        }
    }

    private Bitmap? GetThumb(string path)
    {
        int size = S(50);
        string key = path + "|" + size;
        if (thumbs.TryGetValue(key, out var cached)) return cached;
        if (!File.Exists(path)) return null;
        try
        {
            using var src = new Bitmap(path);
            var dest = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dest))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float scale = Math.Min((float)size / src.Width, (float)size / src.Height);
                int w = Math.Max(1, (int)Math.Round(src.Width * scale));
                int h = Math.Max(1, (int)Math.Round(src.Height * scale));
                g.DrawImage(src, new Rectangle((size - w) / 2, (size - h) / 2, w, h));
            }
            thumbs[key] = dest;
            return dest;
        }
        catch
        {
            return null;
        }
    }

    private void DisposeThumb(string? imagePath)
    {
        if (string.IsNullOrEmpty(imagePath)) return;
        string prefix = imagePath + "|";
        foreach (var key in thumbs.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            thumbs[key].Dispose();
            thumbs.Remove(key);
        }
    }

    private void DisposeAllThumbs()
    {
        foreach (var bmp in thumbs.Values) bmp.Dispose();
        thumbs.Clear();
    }

    // ---------- 图片预览 ----------
    private static bool TryGetPreviewImage(ClipEntry entry, out string path)
    {
        path = "";
        if (entry.Kind == ClipKind.Image && !string.IsNullOrEmpty(entry.ImageFile))
        {
            string p = Path.Combine(ImagesDir, entry.ImageFile);
            if (File.Exists(p))
            {
                path = p;
                return true;
            }
            return false;
        }

        if (entry.Kind == ClipKind.Files && entry.Paths != null)
        {
            foreach (var p in entry.Paths)
            {
                if (File.Exists(p) && ImageExtensions.Contains(Path.GetExtension(p)))
                {
                    path = p;
                    return true;
                }
            }
        }
        return false;
    }

    private void UpdatePreviewTarget()
    {
        int idx = deleteHover >= 0 ? -1 : hoverIndex;
        if (idx < 0 || idx >= items.Count || !TryGetPreviewImage(items[idx], out string path))
        {
            CancelPreview();
            return;
        }

        if (previewWindow != null && previewWindow.Visible && previewWindow.CurrentKey == path)
        {
            pendingPreview = idx;
            return;
        }

        if (pendingPreview != idx || !previewTimer.Enabled)
        {
            previewWindow?.HidePreview();
            pendingPreview = idx;
            previewTimer.Stop();
            previewTimer.Start();
        }
    }

    private void ShowPendingPreview()
    {
        previewTimer.Stop();
        int idx = pendingPreview;
        if (idx < 0 || idx >= items.Count) return;
        if (idx != hoverIndex || deleteHover == idx) return;

        var entry = items[idx];
        if (!TryGetPreviewImage(entry, out string path)) return;

        previewWindow ??= new ImagePreviewForm();
        string title = entry.Kind == ClipKind.Files ? FileDisplayName(path) : "";
        if (!previewWindow.ShowImage(path, path, title, Bounds, DeviceDpi))
            CancelPreview();
    }

    private void CancelPreview()
    {
        pendingPreview = -1;
        previewTimer?.Stop();
        previewWindow?.HidePreview();
    }

    private void ListBox_MouseMove(object? sender, MouseEventArgs e)
    {
        if (itemPointerDown && (Control.MouseButtons & MouseButtons.Left) == 0)
        {
            itemPointerDown = false;
            itemDownIndex = -1;
        }

        if (itemDragging)
        {
            UpdateDragTarget(e.Location);
            return;
        }

        if (itemPointerDown && (Control.MouseButtons & MouseButtons.Left) != 0
            && itemDownIndex >= 0 && itemDownIndex < items.Count)
        {
            int dx = e.X - itemDownPoint.X;
            int dy = e.Y - itemDownPoint.Y;
            if (Math.Abs(dx) > S(4) || Math.Abs(dy) > S(4))
            {
                StartItemDrag(itemDownIndex);
                UpdateDragTarget(e.Location);
                return;
            }
        }

        int idx = listBox.IndexFromPoint(e.Location);
        if (idx < 0 || idx >= items.Count) idx = -1;

        int oldHover = hoverIndex;
        int oldDelete = deleteHover;

        hoverIndex = idx;
        deleteHover = -1;
        if (idx >= 0)
        {
            var r = listBox.GetItemRectangle(idx);
            if (e.X >= r.Right - S(34))
                deleteHover = idx;
        }

        if (oldHover != hoverIndex || oldDelete != deleteHover)
        {
            InvalidateItem(oldHover);
            InvalidateItem(oldDelete);
            InvalidateItem(hoverIndex);
            InvalidateItem(deleteHover);
        }

        UpdatePreviewTarget();
    }

    private void StartItemDrag(int index)
    {
        if (index < 0 || index >= items.Count) return;
        hoverIndex = -1;
        deleteHover = -1;
        CancelPreview();

        dragGhost ??= new DragGhostForm();
        var entry = items[index];
        dragGhost.ShowFor((gg, rect) => RenderGhostContent(gg, entry, rect), S(304), S(64), Cursor.Position);

        itemDragging = true;
        dragItemIndex = index;
        dragInsertIndex = index;
        listBox.Cursor = Cursors.SizeAll;
        listBox.Capture = true;
        listBox.Invalidate();
    }

    private void UpdateDragTarget(Point location)
    {
        int count = items.Count;
        if (count == 0) return;

        int visibleRows = Math.Max(1, listBox.ClientSize.Height / listBox.ItemHeight);
        int oldTop = listBox.TopIndex;

        if (location.Y < S(18) && listBox.TopIndex > 0)
        {
            listBox.TopIndex = Math.Max(0, listBox.TopIndex - 1);
        }
        else if (location.Y > listBox.ClientSize.Height - S(18) && listBox.TopIndex + visibleRows < count)
        {
            int maxTop = Math.Max(0, count - visibleRows);
            listBox.TopIndex = Math.Min(maxTop, listBox.TopIndex + 1);
        }

        int gap;
        var probe = new Point(
            Math.Clamp(location.X, 1, Math.Max(1, listBox.ClientSize.Width - 2)),
            Math.Clamp(location.Y, 0, Math.Max(0, listBox.ClientSize.Height - 1)));
        int idx = listBox.IndexFromPoint(probe);
        if (idx >= 0 && idx < count)
        {
            var r = listBox.GetItemRectangle(idx);
            gap = location.Y < r.Top + r.Height / 2 ? idx : idx + 1;
        }
        else
        {
            int lastVisible = Math.Min(count, listBox.TopIndex + visibleRows);
            var lastRect = listBox.GetItemRectangle(lastVisible - 1);
            gap = location.Y < lastRect.Top ? listBox.TopIndex : lastVisible;
        }

        gap = Math.Clamp(gap, 0, count);
        dragGhost?.FollowCursor(Cursor.Position);
        if (dragInsertIndex != gap || listBox.TopIndex != oldTop)
        {
            dragInsertIndex = gap;
            listBox.Invalidate();
        }
    }

    private void EndItemDrag(bool commit)
    {
        if (!itemDragging) return;
        itemDragging = false;
        dragGhost?.HideGhost();
        if (listBox.Capture) listBox.Capture = false;
        listBox.Cursor = Cursors.Hand;

        int from = dragItemIndex;
        int gap = dragInsertIndex;
        dragItemIndex = -1;
        dragInsertIndex = -1;

        if (commit && from >= 0 && from < items.Count && gap >= 0)
        {
            int to = gap > from ? gap - 1 : gap;
            to = Math.Clamp(to, 0, items.Count - 1);
            if (to != from)
            {
                int top = listBox.TopIndex;
                var entry = items[from];
                items.RemoveAt(from);
                items.Insert(to, entry);
                SaveState();
                RefreshList();
                suppressNextClick = true;
                listBox.TopIndex = Math.Min(top, Math.Max(0, items.Count - 1));
                return;
            }
        }

        suppressNextClick = commit;
        listBox.Invalidate();
    }

    private void InvalidateItem(int idx)
    {
        if (idx < 0 || idx >= listBox.Items.Count) return;
        var r = listBox.GetItemRectangle(idx);
        if (r.Height > 0) listBox.Invalidate(r);
    }

    private void ListBox_MouseLeave(object? sender, EventArgs e)
    {
        if (itemDragging) return;
        CancelPreview();
        if (hoverIndex == -1 && deleteHover == -1) return;
        int oldHover = hoverIndex;
        int oldDelete = deleteHover;
        hoverIndex = -1;
        deleteHover = -1;
        InvalidateItem(oldHover);
        InvalidateItem(oldDelete);
    }

    private void ListBox_MouseWheel(object? sender, MouseEventArgs e)
    {
        if (itemDragging) return;
        CancelPreview();
        if (hoverIndex != -1 || deleteHover != -1)
        {
            int oldHover = hoverIndex;
            int oldDelete = deleteHover;
            hoverIndex = -1;
            deleteHover = -1;
            InvalidateItem(oldHover);
            InvalidateItem(oldDelete);
        }
    }

    private void ListBox_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            suppressNextClick = false;
            itemPointerDown = true;
            itemDownPoint = e.Location;
            itemDownIndex = -1;
            int idx = listBox.IndexFromPoint(e.Location);
            if (idx >= 0 && idx < items.Count)
            {
                var r = listBox.GetItemRectangle(idx);
                if (e.X < r.Right - S(34))
                    itemDownIndex = idx; // 删除按钮上不启动拖动
            }
            return;
        }

        if (e.Button != MouseButtons.Right) return;
        CancelPreview();
        int ridx = listBox.IndexFromPoint(e.Location);
        if (ridx < 0 || ridx >= items.Count) return;
        ShowContextMenu(ridx, e.Location);
    }

    private void ListBox_MouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        itemPointerDown = false;
        itemDownIndex = -1;
        if (itemDragging)
            EndItemDrag(true);
    }

    private void ListBox_MouseCaptureChanged(object? sender, EventArgs e)
    {
        if (itemDragging && !listBox.Capture)
            EndItemDrag(true);
    }

    private void ListBox_MouseClick(object? sender, MouseEventArgs e)
    {
        if (itemDragging) return; // 拖动过程中 ListBox 可能提前触发 MouseClick，不执行粘贴
        if (suppressNextClick)
        {
            suppressNextClick = false;
            return;
        }
        CancelPreview();
        if (e.Button != MouseButtons.Left) return;
        int idx = listBox.IndexFromPoint(e.Location);
        if (idx < 0 || idx >= items.Count) return;

        var r = listBox.GetItemRectangle(idx);
        bool onDelete = e.X >= r.Right - S(34);
        if (onDelete) DeleteAt(idx);
        else PasteAt(idx);
    }

    private void ShowContextMenu(int idx, Point location)
    {
        var menu = new DarkContextMenu();
        menu.AddItem("复制到剪贴板", (_, _) => CopyOnly(idx));
        menu.AddSeparator();
        menu.AddItem("删除", (_, _) => DeleteAt(idx), DarkMenuPalette.Danger);
        menu.Closed += (_, _) => menu.Dispose();
        menu.Show(listBox, location);
    }

    // ---------- 工具方法 ----------
    private static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool lastSpace = false;
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!lastSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                lastSpace = false;
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static string FormatTime(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 60) return "刚刚";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} 分钟前";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} 小时前";
        if (d.TotalDays < 7) return $"{(int)d.TotalDays} 天前";
        return t.ToString("yyyy-MM-dd HH:mm");
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.##} MB";
    }

    private static string FileDisplayName(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    // ---------- 持久化 ----------
    private void LoadState()
    {
        try
        {
            if (File.Exists(DataFile))
            {
                var st = JsonSerializer.Deserialize<AppState>(File.ReadAllText(DataFile));
                if (st != null)
                {
                    savedX = st.X;
                    savedY = st.Y;
                    if (st.Items != null)
                    {
                        foreach (var it in st.Items)
                        {
                            if (IsValidEntry(it))
                                items.Add(it);
                            if (items.Count >= MaxItems) break;
                        }
                    }
                }
            }
        }
        catch { /* 数据损坏时忽略，从空列表开始 */ }
    }

    private static bool IsValidEntry(ClipEntry it)
    {
        switch (it.Kind)
        {
            case ClipKind.Image:
                return !string.IsNullOrEmpty(it.ImageFile)
                       && File.Exists(Path.Combine(ImagesDir, it.ImageFile));
            case ClipKind.Files:
                return it.Paths != null && it.Paths.Count > 0;
            default:
                return !string.IsNullOrEmpty(it.Text);
        }
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var st = new AppState { Items = items, X = Left, Y = Top };
            File.WriteAllText(DataFile, JsonSerializer.Serialize(st));
        }
        catch { /* 保存失败不影响使用 */ }
    }
}
