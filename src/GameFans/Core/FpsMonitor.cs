using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace GameFans.Core;

/// <param name="FrameTimes">Time between consecutive frames (ms), oldest first, last few seconds.</param>
/// <summary>A frame that took much longer than the ones around it.</summary>
public sealed record FrameSpike(int Pid, DateTime When, double FrameMs, double TypicalMs);

public sealed record FpsReading(int Pid, string Process, double Current, double Min, double FrameTimeMs, double[] FrameTimes);

/// <summary>
/// Counts presented frames per process through ETW (the same events PresentMon uses):
/// DXGI covers DirectX 10/11/12 games, D3D9 the older ones. Needs admin rights.
/// </summary>
public sealed class FpsMonitor : IDisposable
{
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int DxgiPresentStart = 42;
    private const int D3D9PresentStart = 1;
    private const string SessionName = "GameFans-FPS";

    private sealed class Counter
    {
        /// <summary>
        /// When each frame was presented, in ms, taken from the event itself. ETW delivers events
        /// in batches about once a second, so the arrival time is useless for measuring frame rate.
        /// </summary>
        public readonly Queue<double> Frames = new();
        /// <summary>Longer history for the frame-time graph.</summary>
        public readonly Queue<double> History = new();
        public long LastArrival;

        // Running "typical frame time" (median of the last 120 frames) for spike detection.
        public readonly double[] Ring = new double[120];
        public int RingCount, RingPos, SinceMedian;
        public double Median, LastFrameMs;
        public double Min = double.MaxValue;
        public long LastSample;
        public long MinFrom = Stopwatch.GetTimestamp() + 5 * Stopwatch.Frequency;
    }

    private readonly ConcurrentDictionary<int, Counter> _counters = new();
    private TraceEventSession? _session;
    private Thread? _thread;
    private int _target;
    public string? Error { get; private set; }
    public bool Running => _session != null;

    public void Start()
    {
        if (_session != null) return;
        try
        {
            // A previous crash may have left the session alive: this name replaces it.
            _session = new TraceEventSession(SessionName) { StopOnDispose = true };
            _session.EnableProvider(DxgiProvider, TraceEventLevel.Informational);
            _session.EnableProvider(D3D9Provider, TraceEventLevel.Informational);
            _session.Source.AllEvents += OnEvent;
            _thread = new Thread(() =>
            {
                try { _session?.Source.Process(); }
                catch (Exception ex) { Error = ex.Message; Log.Write("FPS: " + ex.Message); }
            }) { IsBackground = true, Name = "FpsMonitor" };
            _thread.Start();
            Error = null;
            Log.Write("Misura FPS avviata");
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Log.Write("Impossibile avviare la misura FPS: " + ex.Message);
            Stop();
        }
    }

    public void Stop()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
        _counters.Clear();
    }

    private void OnEvent(TraceEvent e)
    {
        var id = (int)e.ID;
        if (!((e.ProviderGuid == DxgiProvider && id == DxgiPresentStart) || (e.ProviderGuid == D3D9Provider && id == D3D9PresentStart)))
            return;
        var c = _counters.GetOrAdd(e.ProcessID, _ => new Counter());
        lock (c)
        {
            c.Frames.Enqueue(e.TimeStampRelativeMSec);
            c.LastArrival = Stopwatch.GetTimestamp();
            // Keep one second of history, measured on the presentation clock.
            var latest = e.TimeStampRelativeMSec;
            while (c.Frames.Count > 0 && latest - c.Frames.Peek() > WindowMs) c.Frames.Dequeue();
            c.History.Enqueue(latest);
            while (c.History.Count > 0 && latest - c.History.Peek() > HistoryMs) c.History.Dequeue();
            DetectSpike(c, e.ProcessID, latest, e.TimeStamp);
        }
    }

    private readonly ConcurrentQueue<FrameSpike> _spikes = new();

    /// <summary>Frames much slower than the typical one, oldest first.</summary>
    public bool TryTakeSpike(out FrameSpike spike) => _spikes.TryDequeue(out spike!);

    private void DetectSpike(Counter c, int pid, double frameMs, DateTime when)
    {
        if (c.LastFrameMs <= 0) { c.LastFrameMs = frameMs; return; }
        var interval = frameMs - c.LastFrameMs;
        c.LastFrameMs = frameMs;
        if (interval <= 0) return;

        c.Ring[c.RingPos] = interval;
        c.RingPos = (c.RingPos + 1) % c.Ring.Length;
        c.RingCount = Math.Min(c.RingCount + 1, c.Ring.Length);
        if (++c.SinceMedian >= 30 || c.Median == 0)
        {
            c.SinceMedian = 0;
            var tmp = c.Ring.Take(c.RingCount).OrderBy(v => v).ToArray();
            c.Median = tmp[tmp.Length / 2];
        }
        // Needs a stable baseline first. A spike is clearly visible: more than 2.2x the typical
        // frame and at least 8 ms longer. Pauses longer than 10 s are not stutters (menus, alt-tab).
        if (c.RingCount < 60 || c.Median <= 0) return;
        if (interval > c.Median * 2.2 && interval - c.Median > 8 && interval < 10_000)
        {
            _spikes.Enqueue(new FrameSpike(pid, when, interval, c.Median));
            while (_spikes.Count > 500) _spikes.TryDequeue(out _);
        }
    }

    private const double WindowMs = 1000;
    private const double HistoryMs = 5000;

    /// <summary>Picks the process to measure and returns its frame rate.</summary>
    /// <param name="preferredExe">Exe of the active game, if any.</param>
    public FpsReading? Read(string? preferredExe)
    {
        if (_session == null) return null;
        var now = Stopwatch.GetTimestamp();
        var window = Stopwatch.Frequency;   // 1 s
        var self = Environment.ProcessId;

        // A process that stopped presenting (paused, minimized, closed) has no frame rate.
        // Allow for ETW's ~1 s delivery delay before deciding that.
        foreach (var (pid, c) in _counters)
        {
            lock (c)
            {
                if (now - c.LastArrival > window * 2.5) { c.Frames.Clear(); c.History.Clear(); }
                if (c.Frames.Count == 0 && now - c.LastArrival > 30 * window) _counters.TryRemove(pid, out _);
            }
        }

        var target = ChooseTarget(preferredExe, self);
        if (target == 0 || !_counters.TryGetValue(target, out var counter)) return null;
        if (target != _target)
        {
            _target = target;
            lock (counter)
            {
                // New game: new minimum, ignoring the first seconds (loading, alt-tab).
                counter.Min = double.MaxValue;
                counter.MinFrom = now + 5 * window;
            }
        }

        double fps;
        double[] frameTimes;
        lock (counter)
        {
            var h = counter.History.ToArray();
            frameTimes = new double[Math.Max(0, h.Length - 1)];
            for (var i = 1; i < h.Length; i++) frameTimes[i - 1] = h[i] - h[i - 1];
            // Frames between the first and last presentation of the last second.
            fps = 0;
            if (counter.Frames.Count >= 2)
            {
                var spanMs = counter.Frames.Last() - counter.Frames.Peek();
                if (spanMs > 200) fps = (counter.Frames.Count - 1) * 1000.0 / spanMs;
            }
            if (now - counter.LastSample >= window / 2)
            {
                counter.LastSample = now;
                // Only real gameplay counts: the game must be in front, and near-zero rates
                // (loading screens, alt-tab, pause) are not a meaningful minimum.
                if (fps >= 5 && now >= counter.MinFrom && ForegroundPid() == target)
                    counter.Min = Math.Min(counter.Min, fps);
            }
        }
        return new FpsReading(target, ProcessName(target), Math.Round(fps), counter.Min == double.MaxValue ? Math.Round(fps) : Math.Round(counter.Min),
            fps > 0 ? Math.Round(1000 / fps, 1) : 0, frameTimes);
    }

    public void ResetMin()
    {
        var now = Stopwatch.GetTimestamp();
        foreach (var c in _counters.Values)
            lock (c)
            {
                c.Min = double.MaxValue;
                c.MinFrom = now + 2 * Stopwatch.Frequency;
            }
    }

    private int ChooseTarget(string? preferredExe, int self)
    {
        var active = _counters.Where(kv => kv.Key != self && kv.Value.Frames.Count > 0).Select(kv => kv.Key).ToList();
        if (active.Count == 0) return 0;

        if (!string.IsNullOrEmpty(preferredExe))
        {
            var name = Path.GetFileNameWithoutExtension(preferredExe);
            foreach (var pid in active)
                if (string.Equals(ProcessName(pid), name, StringComparison.OrdinalIgnoreCase)) return pid;
        }

        var fg = ForegroundPid();
        if (fg != 0 && active.Contains(fg) && !NotAGame.Contains(ProcessName(fg))) return fg;

        // Keep measuring the same process while it still draws, so the minimum isn't reset.
        if (_target != 0 && active.Contains(_target) && !NotAGame.Contains(ProcessName(_target))) return _target;

        // Fall back to the busiest presenter, skipping the desktop, browsers and web views.
        return active.Where(p => !NotAGame.Contains(ProcessName(p)))
                     .OrderByDescending(p => { var c = _counters[p]; lock (c) return c.Frames.Count; })
                     .FirstOrDefault();
    }

    private static readonly HashSet<string> NotAGame = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "dwm", "explorer", "msedgewebview2", "msedge", "chrome", "firefox", "opera", "brave", "Discord",
        "Teams", "ms-teams", "steamwebhelper", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "TextInputHost", "ApplicationFrameHost", "GameFans", "claude",
    };

    private readonly ConcurrentDictionary<int, string> _names = new();
    private string ProcessName(int pid) => _names.GetOrAdd(pid, p =>
    {
        try { using var pr = Process.GetProcessById(p); return pr.ProcessName; } catch { return ""; }
    });

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);

    /// <summary>
    /// True when the foreground window belongs to <paramref name="pid"/> and fills its whole monitor
    /// without a title bar: exclusive fullscreen or borderless windowed, i.e. how games run.
    /// </summary>
    public static bool IsFullscreenForeground(int pid)
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var fgPid);
        if (fgPid != pid) return false;
        const int GWL_STYLE = -16, WS_CAPTION = 0x00C00000;
        if ((GetWindowLong(h, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false;
        if (!GetWindowRect(h, out var r)) return false;
        var b = System.Windows.Forms.Screen.FromHandle(h).Bounds;
        return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
    }

    public static int ForegroundPid()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(h, out var pid);
        return (int)pid;
    }

    public void Dispose() => Stop();
}
