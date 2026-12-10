using System.Runtime.InteropServices;
using System.Text.Json;

namespace GameFans.Core;

/// <summary>
/// Turns monitors down to zero brightness over DDC/CI and back. Used on the lock screen, where nothing
/// can be drawn and standby is undone at once by devices that report all the time (wheels, pedals).
/// Standby must not follow: a monitor woken from it shows its normal brightness again.
/// The original values are saved to disk first, so they come back even if the app is closed in between.
/// Monitors without DDC/CI are left alone. DDC/CI is slow: don't call this on the UI thread.
/// </summary>
public static class MonitorBrightness
{
    private const byte Luminance = 0x10;
    private static readonly string SavedPath = System.IO.Path.Combine(SettingsStore.Dir, "oled-brightness.json");
    private static readonly object Gate = new();

    /// <param name="screens">Windows device names (\\.\DISPLAY1) of the monitors to turn down.</param>
    public static void Dim(IReadOnlyCollection<string> screens)
    {
        lock (Gate)
        {
            var saved = Load();
            ForEachMonitor((screen, key, handle) =>
            {
                if (!screens.Contains(screen)) return;
                if (!GetVCPFeatureAndVCPFeatureReply(handle, Luminance, out _, out var current, out var max) || max == 0) return;
                if (current == 0)
                {
                    if (!saved.ContainsKey(key)) return;   // the user keeps it at zero
                    // Already lowered, but a standby in between can bring the picture back: send a real change.
                    SetVCPFeature(handle, Luminance, 1);
                    Thread.Sleep(200);
                }
                // Never overwrite a value still waiting to be restored.
                saved.TryAdd(key, current);
                if (!Save(saved)) return;   // without a saved copy, don't touch the monitor
                if (SetVCPFeature(handle, Luminance, 0)) Log.Write($"Protezione OLED: luminosità di {screen} a 0 (era {saved[key]})");
            });
        }
    }

    /// <summary>Current brightness in percent of every monitor that answers over DDC/CI, by device name.</summary>
    public static Dictionary<string, int> Read()
    {
        lock (Gate)
        {
            var saved = Load();
            var result = new Dictionary<string, int>();
            ForEachMonitor((screen, key, handle) =>
            {
                if (!GetVCPFeatureAndVCPFeatureReply(handle, Luminance, out _, out var current, out var max) || max == 0) return;
                // While lowered for the lock screen, the real value is the saved one.
                var value = saved.TryGetValue(key, out var original) ? original : current;
                result.TryAdd(screen, (int)Math.Round(value * 100.0 / max));
            });
            return result;
        }
    }

    /// <summary>False when the monitor doesn't answer, or is still lowered for the lock screen.</summary>
    public static bool SetPercent(string screen, int percent)
    {
        lock (Gate)
        {
            var saved = Load();
            var done = false;
            ForEachMonitor((name, key, handle) =>
            {
                if (name != screen || saved.ContainsKey(key)) return;
                if (!GetVCPFeatureAndVCPFeatureReply(handle, Luminance, out _, out var current, out var max) || max == 0) return;
                var value = (uint)Math.Round(Math.Clamp(percent, 0, 100) * max / 100.0);
                done = value == current || SetVCPFeature(handle, Luminance, value);
            });
            return done;
        }
    }

    /// <summary>Puts back every saved brightness. What fails stays saved and is retried next time.</summary>
    public static void Restore()
    {
        lock (Gate)
        {
            var saved = Load();
            // A monitor that is just waking up can miss the first commands.
            for (var attempt = 0; saved.Count > 0 && attempt < 5; attempt++)
            {
                if (attempt > 0) Thread.Sleep(1000);
                ForEachMonitor((screen, key, handle) =>
                {
                    if (!saved.TryGetValue(key, out var value) || !SetVCPFeature(handle, Luminance, value)) return;
                    saved.Remove(key);
                    Log.Write($"Protezione OLED: luminosità di {screen} ripristinata a {value}");
                });
                Save(saved);
            }
            if (saved.Count > 0) Log.Write("Protezione OLED: luminosità non ancora ripristinata per " + string.Join(", ", saved.Keys));
        }
    }

    private static Dictionary<string, uint> Load()
    {
        try
        {
            if (File.Exists(SavedPath))
                return JsonSerializer.Deserialize<Dictionary<string, uint>>(File.ReadAllText(SavedPath)) ?? new();
        }
        catch (Exception ex) { Log.Write("Lettura luminosità salvata: " + ex.Message); }
        return new();
    }

    private static bool Save(Dictionary<string, uint> values)
    {
        try
        {
            if (values.Count == 0) File.Delete(SavedPath);
            else
            {
                Directory.CreateDirectory(SettingsStore.Dir);
                File.WriteAllText(SavedPath, JsonSerializer.Serialize(values));
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Salvataggio luminosità: " + ex.Message);
            return false;
        }
    }

    private static void ForEachMonitor(Action<string, string, IntPtr> action)
    {
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(monitor, ref info) || !GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0) return true;
            var physical = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, physical)) return true;
            for (var i = 0; i < physical.Length; i++)
            {
                try { action(info.Device, $"{info.Device}#{i}", physical[i].Handle); }
                finally { DestroyPhysicalMonitor(physical[i].Handle); }
            }
            return true;
        }, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int Size;
        public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitor(IntPtr handle);
    [DllImport("dxva2.dll")] private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr handle, byte code, out int type, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetVCPFeature(IntPtr handle, byte code, uint value);
}
