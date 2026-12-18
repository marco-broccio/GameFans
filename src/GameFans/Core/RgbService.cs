using System.Collections.Concurrent;
using System.Diagnostics;

namespace GameFans.Core;

public sealed record RgbZoneInfo(string Id, string Name, bool Addressable, int MaxLeds);
public sealed record RgbStatus(bool Enabled, bool Available, string? Error, string? Product, string? Firmware, List<RgbZoneInfo> Zones, bool WindowsLighting);

/// <summary>
/// Owns the RGB controller on its own thread. Controller effects are sent once;
/// animated effects are computed here at ~30 fps and streamed LED by LED.
/// </summary>
public sealed class RgbService : IDisposable
{
    private static readonly HashSet<string> HardwareModes = new() { "off", "static", "breathing", "flash", "doubleflash", "cycle" };

    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly string _board;
    private volatile bool _running = true;
    private Fusion2Controller? _ctl;
    private string? _error;
    private RgbSettings _cfg = new();
    private readonly Dictionary<string, Color> _lastSolid = new();

    // Context fed by the app for temperature / profile effects.
    private volatile float _cpuTemp, _gpuTemp;
    private volatile int _profileArgb = unchecked((int)0xFF00E5FF);

    public event Action<RgbStatus>? StatusChanged;

    public RgbService(string boardName)
    {
        _board = boardName;
        _thread = new Thread(Loop) { IsBackground = true, Name = "RGB" };
        _thread.Start();
    }

    public RgbStatus Status => new(_cfg.Enabled, _ctl != null, _error, _ctl?.Product, _ctl?.Firmware,
        _ctl?.Zones.Select(z => new RgbZoneInfo(z.Id, z.Name, z.Addressable, z.MaxLeds)).ToList() ?? new(), _windowsLighting);

    private bool _windowsLighting;
    private DateTime _lastLightingCheck;

    /// <summary>
    /// Windows 11 Dynamic Lighting drives LampArray devices (this controller exposes one) and
    /// overwrites our colors while it is on for the device.
    /// </summary>
    public static bool WindowsDynamicLightingActive()
    {
        try
        {
            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Lighting");
            if (root == null) return false;
            if (Convert.ToInt32(root.GetValue("AmbientLightingEnabled", 0)) == 0) return false;
            using var devices = root.OpenSubKey("Devices");
            if (devices == null) return true;
            var ours = devices.GetSubKeyNames().Where(n => n.Contains("VID_048D", StringComparison.OrdinalIgnoreCase)).ToList();
            if (ours.Count == 0) return false;
            return ours.Any(n =>
            {
                using var k = devices.OpenSubKey(n);
                return Convert.ToInt32(k?.GetValue("AmbientLightingEnabled", 1) ?? 1) != 0;
            });
        }
        catch { return false; }
    }

    private void CheckWindowsLighting(bool force = false)
    {
        if (!force && (DateTime.UtcNow - _lastLightingCheck).TotalSeconds < 5) return;
        _lastLightingCheck = DateTime.UtcNow;
        var now = WindowsDynamicLightingActive();
        if (now == _windowsLighting && !force) return;
        var released = _windowsLighting && !now;
        var changed = now != _windowsLighting;
        _windowsLighting = now;
        if (now && changed) Log.Write("RGB: Illuminazione dinamica di Windows attiva su questo controller");
        if (released && _ctl != null)
        {
            // Windows let go: take the LEDs back with the current settings.
            Log.Write("RGB: Illuminazione dinamica disattivata, riapplico gli effetti");
            _ctl.Reacquire();
            _lastSolid.Clear();
            foreach (var zone in _ctl.Zones) ApplyZone(zone, ZoneCfg(zone.Id));
        }
        Notify();
    }

    public void SetContext(double? cpu, double? gpu, string profileColor)
    {
        _cpuTemp = (float)(cpu ?? 0);
        _gpuTemp = (float)(gpu ?? 0);
        _profileArgb = ParseColor(profileColor, Color.FromArgb(0, 229, 255)).ToArgb();
    }

    /// <summary>Applies new settings (deep copy taken by the caller).</summary>
    public void Apply(RgbSettings cfg) => _queue.Add(() =>
    {
        _cfg = cfg;
        if (!cfg.Enabled)
        {
            // Leave the controller alone: whatever it shows now stays until reboot.
            if (_ctl != null) { _ctl.Dispose(); _ctl = null; }
            Notify();
            return;
        }
        if (_ctl == null)
        {
            _ctl = Fusion2Controller.Open(_board, out _error);
            EnsureZoneSettings();
        }
        if (_ctl == null) { Notify(); return; }
        _lastSolid.Clear();
        foreach (var zone in _ctl.Zones) ApplyZone(zone, ZoneCfg(zone.Id));
        CheckWindowsLighting(force: true);
    });

    private void Notify() => StatusChanged?.Invoke(Status);

    private void EnsureZoneSettings()
    {
        if (_ctl == null) return;
        foreach (var z in _ctl.Zones)
            if (_cfg.Zones.All(s => s.Id != z.Id)) _cfg.Zones.Add(new RgbZoneSettings { Id = z.Id });
    }

    private RgbZoneSettings ZoneCfg(string id) => _cfg.Zones.FirstOrDefault(z => z.Id == id) ?? new RgbZoneSettings { Id = id };

    private void ApplyZone(RgbZone zone, RgbZoneSettings s)
    {
        try
        {
            if (zone.Addressable) _ctl!.SetLedCount(zone, Math.Clamp(s.LedCount, 1, zone.MaxLeds));
            if (HardwareModes.Contains(s.Mode))
                _ctl!.SetHardwareEffect(zone, s.Mode, ParseColor(s.Color, Color.Cyan), s.Brightness, 10 - Math.Clamp(s.Speed, 1, 10));
            // Animated modes are drawn by the loop.
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            Log.Write($"RGB zona {zone.Id}: {ex.Message}");
        }
    }

    /// <summary>In game, animated effects are sent 15 times a second instead of 30.</summary>
    public volatile bool Lite;

    private void Loop()
    {
        var sw = Stopwatch.StartNew();
        while (_running)
        {
            var animated = _ctl != null && _cfg.Enabled && _ctl.Zones.Any(z => !HardwareModes.Contains(ZoneCfg(z.Id).Mode));
            if (_queue.TryTake(out var a, animated ? (Lite ? 66 : 33) : 500))
            {
                try { a(); } catch (Exception ex) { Log.Write("RGB: " + ex.Message); }
                continue;
            }
            if (_ctl != null && _cfg.Enabled) CheckWindowsLighting();
            if (!animated) continue;
            try { Frame(sw.Elapsed.TotalSeconds); }
            catch (Exception ex)
            {
                // Device unplugged or taken by another program: drop it and report.
                _error = ex.Message;
                Log.Write("RGB frame: " + ex.Message);
                _ctl?.Dispose();
                _ctl = null;
                Notify();
            }
        }
    }

    // ---------- animated effects ----------

    private void Frame(double t)
    {
        foreach (var zone in _ctl!.Zones)
        {
            var s = ZoneCfg(zone.Id);
            if (HardwareModes.Contains(s.Mode)) continue;
            var n = zone.Addressable ? Math.Clamp(s.LedCount, 1, zone.MaxLeds) : 1;
            var leds = Render(s, n, t);
            if (zone.Addressable) _ctl.SetDirect(zone, leds);
            else
            {
                // 12V RGB has one color: only send when it changes visibly.
                var c = leds[0];
                if (!_lastSolid.TryGetValue(zone.Id, out var prev) || Dist(prev, c) > 6)
                {
                    _ctl.SetSolid(zone, c);
                    _lastSolid[zone.Id] = c;
                }
            }
        }
    }

    private static int Dist(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    /// <summary>Computes one frame. Speed 1–10 scales the animation.</summary>
    public Color[] Render(RgbZoneSettings s, int n, double t)
    {
        var c1 = ParseColor(s.Color, Color.Cyan);
        var c2 = ParseColor(s.Color2, Color.Magenta);
        var bri = Math.Clamp(s.Brightness, 0, 100) / 100.0;
        var speed = 0.15 + Math.Clamp(s.Speed, 1, 10) * 0.12;   // cycles per second
        var leds = new Color[n];

        for (var i = 0; i < n; i++)
        {
            var x = n == 1 ? 0 : (double)i / n;
            Color c = s.Mode switch
            {
                "rainbow" => Hsv((x - t * speed * 0.5) * 360, 1, 1),
                "wave" => Mix(c1, c2, 0.5 + 0.5 * Math.Sin((x * 2 - t * speed) * Math.PI * 2)),
                "gradient" => Mix(c1, c2, n == 1 ? 0.5 + 0.5 * Math.Sin(t * speed * Math.PI) : x),
                "comet" => Comet(c1, c2, x, t * speed * 0.6, n),
                "temperature" => TempColor(s.TempSource == "gpu" ? _gpuTemp : s.TempSource == "max" ? Math.Max(_cpuTemp, _gpuTemp) : _cpuTemp),
                "profile" => Scale(Color.FromArgb(_profileArgb), 0.75 + 0.25 * Math.Sin(t * speed * Math.PI)),
                _ => c1,
            };
            leds[i] = Scale(c, bri);
        }
        return leds;
    }

    private static Color Comet(Color head, Color bg, double x, double phase, int n)
    {
        var pos = phase - Math.Floor(phase);
        var d = pos - x;
        if (d < 0) d += 1;
        var tail = Math.Max(0, 1 - d * Math.Max(4, n / 6.0));
        return Mix(Scale(bg, 0.12), head, tail);
    }

    /// <summary>Blue under 45 °C → green → amber → red over 85 °C.</summary>
    private static Color TempColor(float t)
    {
        (float at, Color c)[] stops =
        {
            (35, Color.FromArgb(0, 90, 255)), (50, Color.FromArgb(0, 229, 255)), (62, Color.FromArgb(61, 220, 80)),
            (74, Color.FromArgb(255, 176, 0)), (85, Color.FromArgb(255, 30, 30)),
        };
        if (t <= stops[0].at) return stops[0].c;
        for (var i = 1; i < stops.Length; i++)
            if (t <= stops[i].at) return Mix(stops[i - 1].c, stops[i].c, (t - stops[i - 1].at) / (stops[i].at - stops[i - 1].at));
        return stops[^1].c;
    }

    private static Color Mix(Color a, Color b, double k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
    }

    private static Color Scale(Color c, double k) =>
        Color.FromArgb((int)Math.Clamp(c.R * k, 0, 255), (int)Math.Clamp(c.G * k, 0, 255), (int)Math.Clamp(c.B * k, 0, 255));

    private static Color Hsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
    }

    public static Color ParseColor(string? hex, Color fallback)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            var h = hex.TrimStart('#');
            if (h.Length != 6) return fallback;
            return Color.FromArgb(Convert.ToInt32(h[..2], 16), Convert.ToInt32(h[2..4], 16), Convert.ToInt32(h[4..], 16));
        }
        catch { return fallback; }
    }

    public void Dispose()
    {
        if (!_running) return;
        var done = new ManualResetEventSlim();
        try
        {
            _queue.Add(() =>
            {
                // Animated zones would freeze on a random frame: leave their main color as a static light.
                if (_ctl != null && _cfg.Enabled)
                {
                    foreach (var z in _ctl.Zones)
                    {
                        var s = ZoneCfg(z.Id);
                        if (HardwareModes.Contains(s.Mode)) continue;
                        try { _ctl.SetHardwareEffect(z, "static", ParseColor(s.Color, Color.Cyan), s.Brightness, 5); } catch { }
                    }
                }
                _ctl?.Dispose();
                _ctl = null;
                done.Set();
            });
            done.Wait(2000);
        }
        catch { }
        _running = false;
        _queue.CompleteAdding();
    }
}
