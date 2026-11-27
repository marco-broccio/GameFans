using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using GameFans.Core;

namespace GameFans;

public sealed record OverlayData(double? CpuTemp, double? GpuTemp, double? Fps, double? FpsMin, double? CpuLoad = null, double? GpuLoad = null);

/// <summary>
/// Small always-on-top HUD drawn as a per-pixel-alpha layered window, so text stays crisp
/// over any game. Never takes focus; draggable with the mouse unless locked (then click-through).
/// </summary>
public sealed class OverlayForm : Form
{
    private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
        WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8, GWL_EXSTYLE = -20;
    private const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2, WM_EXITSIZEMOVE = 0x232, WM_NCLBUTTONDBLCLK = 0xA3;

    private OverlaySettings _cfg = new();
    private OverlayData _data = new(null, null, null, null);

    public event Action<Point>? Moved;
    public event Action? ResetMinRequested;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "GameFans Overlay";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            if (_cfg.Locked) cp.ExStyle |= WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public void Apply(OverlaySettings cfg)
    {
        var lockChanged = cfg.Locked != _cfg.Locked;
        _cfg = cfg;
        var w = Math.Clamp(cfg.Width, 60, 1200);
        var h = Math.Clamp(cfg.Height, 20, 300);
        var pos = ClampToScreen(new Rectangle(cfg.X, cfg.Y, w, h));
        if (Bounds != pos) Bounds = pos;
        if (lockChanged && IsHandleCreated)
        {
            var ex = GetWindowLong(Handle, GWL_EXSTYLE);
            ex = cfg.Locked ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
            SetWindowLong(Handle, GWL_EXSTYLE, ex);
        }
        Render();
    }

    public void ShowData(OverlayData data)
    {
        _data = data;
        Render();
    }

    private static Rectangle ClampToScreen(Rectangle r)
    {
        // Keep it reachable if a monitor was unplugged.
        var screen = Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.IntersectsWith(r)) ?? Screen.PrimaryScreen!;
        var wa = screen.Bounds;
        var x = Math.Clamp(r.X, wa.Left, Math.Max(wa.Left, wa.Right - r.Width));
        var y = Math.Clamp(r.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - r.Height));
        return new Rectangle(x, y, r.Width, r.Height);
    }

    // ---------- drawing ----------

    private static Color TempColor(double? t) => t switch
    {
        null => Color.FromArgb(140, 150, 175),
        < 60 => Color.FromArgb(0, 229, 255),
        < 75 => Color.FromArgb(61, 220, 151),
        < 85 => Color.FromArgb(255, 176, 32),
        _ => Color.FromArgb(255, 77, 94),
    };

    private void Render()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        using var bmp = RenderBitmap(_cfg, _data, Width, Height);
        Present(bmp, (byte)Math.Round(Math.Clamp(_cfg.Opacity, 20, 100) * 2.55));
    }

    /// <summary>Draws the overlay (without the global opacity). Also used for previews.</summary>
    public static Bitmap RenderBitmap(OverlaySettings cfg, OverlayData data, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        var painter = new Painter(cfg, data, width, height);
        painter.DrawPanel(g);
        painter.DrawContent(g);
        return bmp;
    }

    private sealed class Painter(OverlaySettings cfg, OverlayData data, int width, int height)
    {
        private readonly OverlaySettings _cfg = cfg;
        private readonly OverlayData _data = data;
        private int Width => width;
        private int Height => height;

    public void DrawPanel(Graphics g)
    {
        var depth = Math.Clamp(_cfg.Depth, 0, 100) / 100.0;
        var radius = Math.Min(Height / 2f, 14f);
        var shadow = (int)Math.Round(depth * 6);
        var body = new RectangleF(1, 1, Width - 2 - shadow, Height - 2 - shadow);

        // Even at depth 0 keep an (almost) invisible fill so the whole panel can be grabbed.
        if (depth <= 0.01)
        {
            using var hit = new SolidBrush(Color.FromArgb(1, 0, 0, 0));
            g.FillRectangle(hit, 0, 0, Width, Height);
            return;
        }

        if (shadow > 0)
        {
            for (var i = shadow; i >= 1; i--)
            {
                using var sp = RoundRect(new RectangleF(body.X + i, body.Y + i, body.Width, body.Height), radius);
                using var sb = new SolidBrush(Color.FromArgb((int)(18 * depth), 0, 0, 0));
                g.FillPath(sb, sp);
            }
        }

        using var path = RoundRect(body, radius);
        var top = Color.FromArgb((int)(60 + 170 * depth), 26, 30, 48);
        var bottom = Color.FromArgb((int)(60 + 180 * depth), 10, 12, 22);
        using (var fill = new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical))
            g.FillPath(fill, path);
        // Neon border fading from cyan to pink.
        using (var borderBrush = new LinearGradientBrush(body, Color.FromArgb((int)(60 + 170 * depth), 0, 229, 255),
                   Color.FromArgb((int)(60 + 170 * depth), 255, 46, 136), LinearGradientMode.Horizontal))
        using (var border = new Pen(borderBrush, 1.4f))
            g.DrawPath(border, path);
        // Top highlight for a slightly raised look.
        using (var hl = new Pen(Color.FromArgb((int)(50 * depth), 255, 255, 255), 1f))
            g.DrawLine(hl, body.X + radius, body.Y + 1.5f, body.Right - radius, body.Y + 1.5f);
    }

    // Layout pieces. Each value gets a slot sized on its widest possible text (Template),
    // so the overlay never resizes or shifts when the numbers change.
    private enum Kind { Label, Value, Unit, Separator }
    private sealed record Piece(Kind Kind, string Text, string Template, Color Color, bool AlignRight = true);

    private static readonly Color GpuAccent = Color.FromArgb(255, 70, 150);
    private static readonly Color CpuAccent = Color.FromArgb(0, 229, 255);
    private static readonly Color FpsAccent = Color.FromArgb(120, 255, 170);
    private static readonly Color ValueWhite = Color.FromArgb(245, 248, 255);

    private static string NumberFont => FontExists("Bahnschrift SemiBold") ? "Bahnschrift SemiBold" : "Segoe UI Semibold";
    private static string LabelFont => NumberFont;

    private static readonly Dictionary<string, bool> FontCache = new();
    private static bool FontExists(string name)
    {
        lock (FontCache)
        {
            if (FontCache.TryGetValue(name, out var ok)) return ok;
            using var f = new Font(name, 10);
            return FontCache[name] = string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    private List<Piece> BuildPieces()
    {
        string Fmt(double? v) => v is null ? "—" : Math.Round(v.Value).ToString("0");
        var p = new List<Piece>();

        void Group(string name, Color accent, bool showTemp, double? temp, bool showLoad, double? usage)
        {
            if (!showTemp && !showLoad) return;
            if (p.Count > 0) p.Add(new Piece(Kind.Separator, "", "", Color.White));
            p.Add(new Piece(Kind.Label, name, name, accent));
            if (showTemp)
            {
                p.Add(new Piece(Kind.Value, Fmt(temp), "88", TempColor(temp)));
                p.Add(new Piece(Kind.Unit, "°", "°", TempColor(temp)));
            }
            if (showLoad)
            {
                p.Add(new Piece(Kind.Value, Fmt(usage), "100", ValueWhite));
                p.Add(new Piece(Kind.Unit, "%", "%", Color.FromArgb(170, 180, 205)));
            }
        }

        Group("GPU", GpuAccent, _cfg.ShowGpuTemp, _data.GpuTemp, _cfg.ShowGpuLoad, _data.GpuLoad);
        Group("CPU", CpuAccent, _cfg.ShowCpuTemp, _data.CpuTemp, _cfg.ShowCpuLoad, _data.CpuLoad);
        if (_cfg.ShowFps)
        {
            if (p.Count > 0) p.Add(new Piece(Kind.Separator, "", "", Color.White));
            p.Add(new Piece(Kind.Label, "FPS", "FPS", FpsAccent));
            if (_cfg.ShowFpsMin)
            {
                p.Add(new Piece(Kind.Unit, "(", "(", Color.FromArgb(150, 160, 190)));
                p.Add(new Piece(Kind.Value, Fmt(_data.Fps), "888", ValueWhite));
                p.Add(new Piece(Kind.Unit, "-", "-", Color.FromArgb(150, 160, 190)));
                p.Add(new Piece(Kind.Value, Fmt(_data.FpsMin), "888", Color.FromArgb(255, 200, 90), AlignRight: false));
                p.Add(new Piece(Kind.Unit, ")", ")", Color.FromArgb(150, 160, 190)));
            }
            else p.Add(new Piece(Kind.Value, Fmt(_data.Fps), "888", ValueWhite));
        }
        if (p.Count == 0) p.Add(new Piece(Kind.Label, "GameFans", "GameFans", CpuAccent));
        return p;
    }

    public void DrawContent(Graphics g)
    {
        var depth = Math.Clamp(_cfg.Depth, 0, 100);
        var shadow = (int)Math.Round(depth / 100.0 * 6);
        var area = new RectangleF(0, 0, Width - shadow, Height - shadow);
        var pieces = BuildPieces();

        using var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

        // Size only depends on the settings (templates), never on the live values.
        var size = area.Height * 0.60f;
        float Gap(float s) => s * 0.22f;
        float SepGap(float s) => s * 0.55f;
        float PieceWidth(Graphics gr, Piece pc, Font big, Font small, Font lbl) => pc.Kind switch
        {
            Kind.Separator => SepGap(big.Size) * 2,
            Kind.Label => gr.MeasureString(pc.Template, lbl, int.MaxValue, fmt).Width + Gap(big.Size),
            // ° and % close a value: leave room before the next one.
            Kind.Unit => gr.MeasureString(pc.Template, small, int.MaxValue, fmt).Width + Gap(big.Size) * (pc.Text is "°" or "%" ? 1.1f : 0.35f),
            _ => gr.MeasureString(pc.Template, big, int.MaxValue, fmt).Width,
        };

        float total;
        Font Big(float s) => new(NumberFont, s, FontStyle.Regular, GraphicsUnit.Pixel);
        Font Small(float s) => new(NumberFont, s * 0.55f, FontStyle.Regular, GraphicsUnit.Pixel);
        Font Lbl(float s) => new(LabelFont, s * 0.48f, FontStyle.Regular, GraphicsUnit.Pixel);
        while (true)
        {
            using var b = Big(size); using var sm = Small(size); using var lb = Lbl(size);
            total = pieces.Sum(pc => PieceWidth(g, pc, b, sm, lb));
            if (total <= area.Width - area.Height * 0.45f || size <= 8) break;
            size *= 0.94f;
        }

        using var bigF = Big(size);
        using var smallF = Small(size);
        using var lblF = Lbl(size);
        var x = area.X + (area.Width - total) / 2;
        // Bahnschrift's cap height is ~0.7 em: center the digits optically.
        var capTop = area.Y + (area.Height - size * 0.70f) / 2 - size * 0.17f;
        var glow = depth >= 40;
        var lastTextEnd = x;

        foreach (var pc in pieces)
        {
            var slot = PieceWidth(g, pc, bigF, smallF, lblF);
            if (pc.Kind == Kind.Separator)
            {
                var sx = x + slot / 2;
                using var sep = new LinearGradientBrush(new RectangleF(sx - 1, area.Y, 2, area.Height),
                    Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical);
                sep.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
                    Positions = new[] { 0f, 0.5f, 1f },
                };
                g.FillRectangle(sep, sx - 0.75f, area.Y + area.Height * 0.2f, 1.5f, area.Height * 0.6f);
                x += slot;
                continue;
            }

            var font = pc.Kind switch { Kind.Label => lblF, Kind.Unit => smallF, _ => bigF };
            var textW = g.MeasureString(pc.Text, font, int.MaxValue, fmt).Width;
            var tx = pc.Kind == Kind.Value
                ? (pc.AlignRight ? x + slot - textW : x)
                // The closing bracket hugs the minimum; its slot stays reserved so nothing else moves.
                : pc.Text == ")" ? lastTextEnd + size * 0.04f
                : x;
            lastTextEnd = tx + textW;
            // Labels and units sit on the digits' baseline.
            var ty = pc.Kind switch
            {
                Kind.Label => capTop + size * 0.70f - font.Size * 0.70f + size * 0.01f,
                Kind.Unit => pc.Text is "°" ? capTop : capTop + size * 0.70f - font.Size * 0.70f,
                _ => capTop,
            };

            // Winding fill: Bahnschrift builds glyphs like "4" from overlapping strokes, and the
            // default alternate fill would punch a hole where they overlap.
            using var gp = new GraphicsPath(FillMode.Winding);
            gp.AddString(pc.Text, font.FontFamily, (int)font.Style, font.Size, new PointF(tx, ty), fmt);
            if (!glow)
            {
                // Transparent panel: a dark outline keeps it readable over any game.
                using var outline = new Pen(Color.FromArgb(210, 0, 0, 0), Math.Max(2f, font.Size / 6f)) { LineJoin = LineJoin.Round };
                g.DrawPath(outline, gp);
            }
            else if ((pc.Kind == Kind.Value || pc.Kind == Kind.Label) && pc.Color != ValueWhite)
            {
                // Soft neon glow in the value's own color.
                foreach (var (w, a) in new[] { (font.Size * 0.32f, 28), (font.Size * 0.16f, 50) })
                {
                    using var halo = new Pen(Color.FromArgb(a, pc.Color), w) { LineJoin = LineJoin.Round };
                    g.DrawPath(halo, gp);
                }
            }
            using var brush = new SolidBrush(pc.Color);
            g.FillPath(brush, gp);
            x += slot;
        }
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    }

    // ---------- layered window ----------

    private void Present(Bitmap bmp, byte alpha)
    {
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        var hBmp = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memDc, hBmp);
        try
        {
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var dst = new POINT(Left, Top);
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            // Some games push themselves above other topmost windows: reassert.
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _cfg.Locked) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_EXITSIZEMOVE) Moved?.Invoke(Location);
        if (m.Msg == WM_NCLBUTTONDBLCLK) ResetMinRequested?.Invoke();
        base.WndProc(ref m);
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        Render();
    }

    // ---------- interop ----------

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int Cx, Cy; public SIZE(int x, int y) { Cx = x; Cy = y; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
