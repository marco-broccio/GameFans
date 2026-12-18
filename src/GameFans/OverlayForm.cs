using System.Runtime.InteropServices;
using GameFans.Core;

namespace GameFans;

/// <summary>
/// Small always-on-top HUD drawn as a per-pixel-alpha layered window, so text stays crisp
/// over any game. Never takes focus; draggable with the mouse unless locked (then click-through).
/// Drawing lives in <see cref="OverlayPainter"/>.
/// </summary>
public sealed class OverlayForm : Form
{
    private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
        WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8, GWL_EXSTYLE = -20;
    private const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2, WM_EXITSIZEMOVE = 0x232, WM_NCLBUTTONDBLCLK = 0xA3;

    private OverlaySettings _cfg = new();
    private OverlayData _data = new();
    private long _topmostAt;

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
        var size = OverlayPainter.PreferredSize(cfg);
        var pos = ClampToScreen(new Rectangle(cfg.X, cfg.Y, size.Width, size.Height));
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

    /// <summary>Draws the overlay without a window (preview in the app, tests).</summary>
    public static Bitmap RenderBitmap(OverlaySettings cfg, OverlayData data, int width, int height) =>
        OverlayPainter.Render(cfg, data, width, height);

    private static Rectangle ClampToScreen(Rectangle r)
    {
        // Keep it reachable if a monitor was unplugged.
        var screen = Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.IntersectsWith(r)) ?? Screen.PrimaryScreen!;
        var wa = screen.Bounds;
        var x = Math.Clamp(r.X, wa.Left, Math.Max(wa.Left, wa.Right - r.Width));
        var y = Math.Clamp(r.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - r.Height));
        return new Rectangle(x, y, r.Width, r.Height);
    }

    private void Render()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        using var bmp = OverlayPainter.Render(_cfg, _data, Width, Height);
        Present(bmp, (byte)Math.Round(Math.Clamp(_cfg.Opacity, 20, 100) * 2.55));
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
            // Some games push themselves above other topmost windows: reassert, once a second is enough.
            if (Environment.TickCount64 - _topmostAt >= 1000)
            {
                _topmostAt = Environment.TickCount64;
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }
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
