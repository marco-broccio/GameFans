using System.Runtime.InteropServices;

namespace GameFans.Core;

/// <summary>
/// Turns the picture of every monitor black through the Windows magnifier's color filter. Unlike a window it also
/// covers the lock screen, and unlike standby it isn't undone by wheels and pedals that report all the time.
/// Windows removes the filter by itself if the app is closed. Call it always from the UI thread.
/// </summary>
public static class ScreenBlackout
{
    private static bool _ready;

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

    [DllImport("magnification.dll")] private static extern bool MagInitialize();
    [DllImport("magnification.dll")] private static extern bool MagSetFullscreenColorEffect([In] float[] matrix);
}
