using System.Runtime.InteropServices;

namespace GameFans.Core;

/// <summary>
/// Turns the picture of every monitor black through the Windows magnifier's color filter. Unlike a window it also
/// covers the lock screen, and unlike standby it isn't undone by wheels and pedals that report all the time.
/// Windows removes the filter by itself if the app is closed. Call it always from the UI thread.
/// </summary>
public static class ScreenBlackout
{
    private static bool _ready, _pointerHidden;

    public static bool Active { get; private set; }

    /// <summary>False when Windows refuses the filter.</summary>
    public static bool Set(bool black)
    {
        if (black == Active) return true;
        try
        {
            if (!_ready && !(_ready = MagInitialize())) return false;
            // 5x5 color matrix: all zero is black, the identity leaves the colors alone.
            var matrix = new float[25];
            matrix[18] = matrix[24] = 1;
            if (!black) matrix[0] = matrix[6] = matrix[12] = 1;
            if (!MagSetFullscreenColorEffect(matrix)) return false;
            Active = black;
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Filtro schermo nero: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Hides the mouse pointer everywhere, also on the lock screen: the graphics card draws it on top of the picture,
    /// so the filter doesn't touch it. Every Windows cursor is replaced by a transparent one.
    /// </summary>
    public static void HidePointer(bool hide)
    {
        if (hide == _pointerHidden) return;
        _pointerHidden = hide;
        if (!hide) { RestorePointer(); return; }
        var and = Enumerable.Repeat((byte)0xFF, 32 * 32 / 8).ToArray();   // all transparent
        foreach (var id in SystemCursors)
        {
            // Windows takes ownership of the cursor: each one needs its own.
            var blank = CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, new byte[and.Length]);
            if (blank != IntPtr.Zero && !SetSystemCursor(blank, id)) DestroyCursor(blank);
        }
    }

    /// <summary>
    /// Reloads the user's own cursors. Also needed at startup: Windows doesn't bring them back by itself
    /// if the app was killed while the pointer was hidden.
    /// </summary>
    public static void RestorePointer() => SystemParametersInfo(0x57, 0, IntPtr.Zero, 0);   // SPI_SETCURSORS

    // Every OCR_* id of SetSystemCursor.
    private static readonly uint[] SystemCursors =
        { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651 };

    [DllImport("magnification.dll")] private static extern bool MagInitialize();
    [DllImport("magnification.dll")] private static extern bool MagSetFullscreenColorEffect([In] float[] matrix);
    [DllImport("user32.dll")] private static extern IntPtr CreateCursor(IntPtr instance, int x, int y, int width, int height, byte[] and, byte[] xor);
    [DllImport("user32.dll")] private static extern bool SetSystemCursor(IntPtr cursor, uint id);
    [DllImport("user32.dll")] private static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
}
