using System.Runtime.InteropServices;

namespace GameFans;

/// <summary>
/// Black window covering one monitor. Half transparent it dims and lets clicks through;
/// opaque it turns the OLED pixels off, hides the mouse pointer and swallows the click that wakes it.
/// Never takes the focus.
/// </summary>
public sealed class OledCoverForm : Form
{
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000,
        WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8, GWL_EXSTYLE = -20;

    private static readonly Cursor Invisible = CreateInvisibleCursor();

    public OledCoverForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        TopMost = true;
        Text = "GameFans OLED";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return cp;
        }
    }

    /// <param name="dimPercent">100 = completely black.</param>
    public void Cover(Rectangle screen, int dimPercent)
    {
        var black = dimPercent >= 100;
        Cursor = black ? Invisible : Cursors.Default;
        if (Bounds != screen) Bounds = screen;
        if (!Visible) Show();
        Bounds = screen;   // showing on a monitor with another scaling can resize the window

        var ex = GetWindowLong(Handle, GWL_EXSTYLE) | WS_EX_LAYERED;
        ex = black ? ex & ~WS_EX_TRANSPARENT : ex | WS_EX_TRANSPARENT;
        SetWindowLong(Handle, GWL_EXSTYLE, ex);
        // Not Form.Opacity: at 100% it leaves the previous transparency on the window, which never got really black.
        SetLayeredWindowAttributes(Handle, 0, (byte)(Math.Clamp(dimPercent, 0, 100) * 255 / 100), 0x2);   // LWA_ALPHA
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // topmost, no focus
    }

    private static Cursor CreateInvisibleCursor()
    {
        using var bmp = new Bitmap(32, 32);
        return new Cursor(bmp.GetHicon());
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
