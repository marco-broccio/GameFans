using System.Diagnostics;
using System.Text.Json;

namespace GameFans.Core;

public sealed record StutterCause(string Title, string Detail, int Weight);

/// <summary>Sensor values around the event, shown in the log.</summary>
public sealed record StutterSnapshot(
    double? Fps, double? GpuLoad, double? CpuLoad, double? CpuMaxCore, double? GpuTemp, double? CpuTemp,
    double? GpuClock, double? CpuClock, double? GpuPowerPct, double? VramUsedMb, double? VramTotalMb,
    double? RamUsedGb, double? RamTotalGb, double? DiskActivity, string? Disk, string? TopProcess, double? TopProcessCpu);

public sealed record StutterEvent(
    string Id, DateTime When, string Game, string Kind, string Summary, int Count, double WorstMs, double TypicalMs,
    double? FpsBefore, double? FpsDuring, List<StutterCause> Causes, StutterSnapshot Snapshot);

/// <summary>
/// Watches the game's frame times and, when it stutters or the frame rate drops,
/// looks at what the system was doing around that moment to explain why.
/// </summary>
public sealed class StutterAnalyzer : IDisposable
{
    private sealed record Sample(DateTime At, EngineState? State, int ForegroundPid, double? Fps,
        List<(string Name, double Cpu)> TopProcs);

    private static readonly string FilePath = Path.Combine(SettingsStore.Dir, "stutters.json");
    private const int MaxEvents = 300;

    private readonly List<Sample> _samples = new();
    private readonly List<StutterEvent> _events = new();
    private readonly List<FrameSpike> _pendingSpikes = new();
    private readonly ProcessCpuSampler _procs = new();
    private readonly object _gate = new();
    private DateTime _measureSince = DateTime.MinValue;
    private int _measuredPid;
    private DateTime _lastDrop = DateTime.MinValue;
    private DateTime _dropStart = DateTime.MinValue;

    public event Action<StutterEvent>? Detected;

    public StutterAnalyzer()
    {
        try
        {
            if (File.Exists(FilePath))
                _events.AddRange(JsonSerializer.Deserialize<List<StutterEvent>>(File.ReadAllText(FilePath), Json.Options) ?? new());
        }
        catch (Exception ex) { Log.Write("Registro scatti illeggibile: " + ex.Message); }
    }

    public List<StutterEvent> Events { get { lock (_gate) return _events.ToList(); } }

    public void Clear()
    {
        lock (_gate) _events.Clear();
        Save();
    }

    /// <summary>Called twice a second with the latest system state and frame-rate reading.</summary>
    public void Tick(EngineState? state, FpsReading? reading, FpsMonitor fps, string? gameName, int foregroundPid)
    {
        var now = DateTime.Now;
        var gaming = reading != null && reading.Current >= 15;
        _procs.Active = gaming;
        if (reading?.Pid != _measuredPid)
        {
            // New game or new process: give it time to load before judging.
            _measuredPid = reading?.Pid ?? 0;
            _measureSince = now.AddSeconds(8);
            _pendingSpikes.Clear();
        }

        _samples.Add(new Sample(now, state, foregroundPid, reading?.Current, _procs.Top(excludePid: _measuredPid)));
        _samples.RemoveAll(s => (now - s.At).TotalSeconds > 40);

        // Collect spikes of the measured game that happened while it was in front.
        while (fps.TryTakeSpike(out var sp))
        {
            if (sp.Pid != _measuredPid || sp.When < _measureSince) continue;
            if (ForegroundAt(sp.When) is int fg && fg != sp.Pid) continue;
            _pendingSpikes.Add(sp);
        }

        // Spikes less than 1.5 s apart are one event. A group is closed (and analysed) 3.5 s after
        // its last spike: ETW delivers frames about a second late, and the sensors after the
        // spike must be available too.
        var groups = new List<List<FrameSpike>>();
        foreach (var s in _pendingSpikes.OrderBy(s => s.When))
        {
            if (groups.Count > 0 && (s.When - groups[^1][^1].When).TotalSeconds <= 1.5) groups[^1].Add(s);
            else groups.Add(new() { s });
        }
        _pendingSpikes.Clear();
        foreach (var g in groups)
        {
            if ((now - g[^1].When).TotalSeconds >= 3.5) Emit(Stutter(g, gameName));
            else _pendingSpikes.AddRange(g);
        }

        DetectDrop(now, reading, gameName);
    }

    private int? ForegroundAt(DateTime t) =>
        _samples.Where(s => Math.Abs((s.At - t).TotalSeconds) < 1.5).OrderBy(s => Math.Abs((s.At - t).TotalMilliseconds)).FirstOrDefault()?.ForegroundPid;

    private void DetectDrop(DateTime now, FpsReading? reading, string? gameName)
    {
        if (reading == null || now < _measureSince) return;
        // Baseline: typical frame rate of the previous 20 seconds (excluding the last 2).
        var base_ = _samples.Where(s => s.Fps > 0 && (now - s.At).TotalSeconds is > 2 and < 22).Select(s => s.Fps!.Value).OrderBy(v => v).ToList();
        if (base_.Count < 10) return;
        var baseline = base_[base_.Count / 2];
        if (baseline < 30) return;

        var low = reading.Current < baseline * 0.75;
        if (!low) { _dropStart = DateTime.MinValue; return; }
        if (_dropStart == DateTime.MinValue) { _dropStart = now; return; }
        // At least one second below 75%, and not more than one report every 10 s.
        if ((now - _dropStart).TotalSeconds < 1 || (now - _lastDrop).TotalSeconds < 10) return;
        if (_samples.LastOrDefault()?.ForegroundPid is int fg && fg != reading.Pid) return;
        _lastDrop = now;

        var during = _samples.Where(s => s.At >= _dropStart && s.Fps > 0).Select(s => s.Fps!.Value).DefaultIfEmpty(reading.Current).Min();
        var causes = Diagnose(_dropStart, now, isDrop: true);
        Emit(new StutterEvent(Guid.NewGuid().ToString("N")[..10], _dropStart, gameName ?? reading.Process, "drop",
            $"FPS da {baseline:0} a {during:0}", 1, 0, 0, baseline, during, causes, Snapshot(_dropStart, now)));
    }

    private StutterEvent Stutter(List<FrameSpike> group, string? gameName)
    {
        var worst = group.Max(s => s.FrameMs);
        var typical = group.Average(s => s.TypicalMs);
        var from = group[0].When; var to = group[^1].When;
        var summary = group.Count == 1
            ? $"Fotogramma da {worst:0} ms (di solito {typical:0.0} ms)"
            : $"{group.Count} scatti in {(to - from).TotalSeconds + 0.1:0.0} s, il peggiore da {worst:0} ms";
        return new StutterEvent(Guid.NewGuid().ToString("N")[..10], from, gameName ?? "Gioco", "stutter", summary,
            group.Count, Math.Round(worst, 1), Math.Round(typical, 1), 1000 / typical, null,
            Diagnose(from, to, isDrop: false), Snapshot(from, to));
    }

    // ---------- diagnosis ----------

    private List<Sample> Window(DateTime from, DateTime to) =>
        _samples.Where(s => s.At >= from.AddSeconds(-2) && s.At <= to.AddSeconds(1.2)).ToList();

    private static double? Max(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList(); return l.Count > 0 ? l.Max() : null; }
    private static double? Min(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList(); return l.Count > 0 ? l.Min() : null; }
    private static double? Median(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).OrderBy(x => x).ToList(); return l.Count > 0 ? l[l.Count / 2] : null; }

    private List<StutterCause> Diagnose(DateTime from, DateTime to, bool isDrop)
    {
        var w = Window(from, to);
        var before = _samples.Where(s => s.At < from.AddSeconds(-2) && s.At > from.AddSeconds(-32)).ToList();
        var causes = new List<StutterCause>();
        if (w.Count == 0) return new() { new("Dati insufficienti", "Nessun campione dei sensori intorno all'evento.", 0) };

        var disk = Max(w.Select(s => s.State?.Extra?.DiskActivity));
        var diskName = w.Where(s => s.State?.Extra?.DiskActivity == disk).Select(s => s.State?.Extra?.BusiestDisk).FirstOrDefault();
        if (disk >= 60)
            causes.Add(new("Disco molto attivo", $"{diskName ?? "Un disco"} era al {disk:0}% di attività: tipico quando il gioco carica zone o texture o compila shader, oppure quando un altro programma scrive su disco.", disk >= 90 ? 90 : 70));

        var procs = w.SelectMany(s => s.TopProcs).GroupBy(p => p.Name).Select(gr => (Name: gr.Key, Cpu: gr.Max(p => p.Cpu))).OrderByDescending(p => p.Cpu).FirstOrDefault();
        if (procs.Name != null && procs.Cpu >= 8)
            causes.Add(new("Programma in background", $"{procs.Name} usava il {procs.Cpu:0}% della CPU in quel momento, togliendo tempo al gioco.", procs.Cpu >= 20 ? 85 : 60));

        var maxCore = Max(w.Select(s => s.State?.Extra?.CpuMaxCoreLoad));
        var gpuLoad = Max(w.Select(s => s.State?.GpuLoad));
        if (maxCore >= 95 && (gpuLoad ?? 100) < 85)
            causes.Add(new("CPU al limite su un core", $"Un core era al {maxCore:0}% mentre la GPU era al {gpuLoad:0}%: il thread principale del gioco non riesce a preparare i fotogrammi in tempo e la GPU aspetta.", 75));

        if (isDrop && gpuLoad >= 97)
            causes.Add(new("GPU al massimo", $"La GPU era al {gpuLoad:0}%: la scena è più pesante e la scheda video non riesce a fare di più. È normale in zone complesse; abbassare dettagli o risoluzione aiuta.", 65));

        var gpuClock = Min(w.Select(s => s.State?.Extra?.GpuClock));
        var gpuClockBase = Median(before.Where(s => s.State?.GpuLoad > 50).Select(s => s.State?.Extra?.GpuClock));
        var gpuTemp = Max(w.Select(s => s.State?.GpuTemp));
        var gpuPower = Max(w.Select(s => s.State?.Extra?.GpuPowerPercent));
        if (gpuClock != null && gpuClockBase > 0 && gpuClock < gpuClockBase * 0.88 && (gpuLoad ?? 0) > 60)
        {
            var why = gpuTemp >= 80 ? $"temperatura alta ({gpuTemp:0}°)" : gpuPower >= 95 ? $"limite di potenza ({gpuPower:0}%)" : "limite del driver";
            causes.Add(new("La GPU ha ridotto la frequenza", $"Da circa {gpuClockBase:0} a {gpuClock:0} MHz per {why}.", 70));
        }

        var cpuTemp = Max(w.Select(s => s.State?.CpuTemp));
        if (cpuTemp >= 90)
            causes.Add(new("CPU molto calda", $"La CPU ha raggiunto {cpuTemp:0}°: vicino a questa soglia riduce la frequenza. Un profilo ventole più aggressivo può aiutare.", 65));
        var cpuClock = Min(w.Select(s => s.State?.Extra?.CpuClock));
        var cpuClockBase = Median(before.Select(s => s.State?.Extra?.CpuClock));
        if (cpuClock > 0 && cpuClockBase > 0 && cpuClock < cpuClockBase * 0.85)
            causes.Add(new("La CPU ha ridotto la frequenza", $"Da circa {cpuClockBase:0} a {cpuClock:0} MHz.", 55));

        var vram = Max(w.Select(s => s.State?.Extra?.VramUsedMb));
        var vramTot = Max(w.Select(s => s.State?.Extra?.VramTotalMb));
        if (vram > 0 && vramTot > 0 && vram >= vramTot * 0.95)
            causes.Add(new("VRAM quasi piena", $"{vram:0} MB su {vramTot:0} MB: il gioco deve spostare dati tra memoria video e RAM. Ridurre la qualità delle texture aiuta.", 75));

        var ramUsed = Max(w.Select(s => s.State?.Extra?.RamUsedGb));
        var ramTot = Max(w.Select(s => s.State?.Extra?.RamTotalGb));
        if (ramUsed > 0 && ramTot > 0 && (ramTot - ramUsed < 1.5 || ramUsed >= ramTot * 0.92))
            causes.Add(new("RAM quasi esaurita", $"{ramUsed:0.0} GB su {ramTot:0.0} GB: Windows sposta dati su disco. Chiudere i programmi aperti aiuta.", 75));

        var game = _measuredPid;
        if (w.Any(s => s.ForegroundPid != 0 && s.ForegroundPid != game))
            causes.Add(new("Cambio di finestra", "Un'altra finestra o una notifica è passata in primo piano in quel momento.", 50));

        if (causes.Count == 0)
            causes.Add(new("Nessuna causa evidente dai sensori",
                isDrop
                    ? "Sistema tranquillo: il calo dipende probabilmente dalla scena (più auto, effetti o meteo) o dal motore del gioco."
                    : "Sistema tranquillo: probabile caricamento interno del gioco (shader, risorse) o un limite del motore. Se succede sempre nello stesso punto è il gioco.",
                10));
        return causes.OrderByDescending(c => c.Weight).ToList();
    }

    private StutterSnapshot Snapshot(DateTime from, DateTime to)
    {
        var w = Window(from, to);
        var top = w.SelectMany(s => s.TopProcs).OrderByDescending(p => p.Cpu).FirstOrDefault();
        var disk = Max(w.Select(s => s.State?.Extra?.DiskActivity));
        return new StutterSnapshot(
            Min(w.Select(s => s.Fps)), Max(w.Select(s => s.State?.GpuLoad)), Max(w.Select(s => s.State?.CpuLoad)),
            Max(w.Select(s => s.State?.Extra?.CpuMaxCoreLoad)), Max(w.Select(s => s.State?.GpuTemp)), Max(w.Select(s => s.State?.CpuTemp)),
            Min(w.Select(s => s.State?.Extra?.GpuClock)), Min(w.Select(s => s.State?.Extra?.CpuClock)), Max(w.Select(s => s.State?.Extra?.GpuPowerPercent)),
            Max(w.Select(s => s.State?.Extra?.VramUsedMb)), Max(w.Select(s => s.State?.Extra?.VramTotalMb)),
            Max(w.Select(s => s.State?.Extra?.RamUsedGb)), Max(w.Select(s => s.State?.Extra?.RamTotalGb)),
            disk, w.Where(s => s.State?.Extra?.DiskActivity == disk).Select(s => s.State?.Extra?.BusiestDisk).FirstOrDefault(),
            top.Name, top.Name != null ? Math.Round(top.Cpu, 1) : null);
    }

    private void Emit(StutterEvent e)
    {
        lock (_gate)
        {
            _events.Add(e);
            if (_events.Count > MaxEvents) _events.RemoveRange(0, _events.Count - MaxEvents);
        }
        Log.Write($"{(e.Kind == "drop" ? "Calo FPS" : "Scatto")} in {e.Game}: {e.Summary} · {string.Join(", ", e.Causes.Select(c => c.Title))}");
        Save();
        Detected?.Invoke(e);
    }

    private void Save()
    {
        try
        {
            List<StutterEvent> copy;
            lock (_gate) copy = _events.ToList();
            Directory.CreateDirectory(SettingsStore.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(copy, Json.Options));
        }
        catch (Exception ex) { Log.Write("Salvataggio registro scatti: " + ex.Message); }
    }

    public void Dispose() => _procs.Dispose();
}

/// <summary>
/// CPU use of every process, sampled once a second on a low-priority thread,
/// only while a game is being measured.
/// </summary>
public sealed class ProcessCpuSampler : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _running = true;
    private volatile List<(int Pid, string Name, double Cpu)> _last = new();
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _prev = new();

    public volatile bool Active;

    public ProcessCpuSampler()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "ProcessCpu", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private static readonly HashSet<string> Ignore = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System", "GameFans", "msedgewebview2" };

    private void Loop()
    {
        var cores = Environment.ProcessorCount;
        while (_running)
        {
            Thread.Sleep(1000);
            if (!Active) { _prev.Clear(); _last = new(); continue; }
            var now = DateTime.UtcNow;
            var list = new List<(int, string, double)>();
            var seen = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (Ignore.Contains(p.ProcessName)) continue;
                    var cpu = p.TotalProcessorTime;
                    seen.Add(p.Id);
                    if (_prev.TryGetValue(p.Id, out var prev))
                    {
                        var pct = (cpu - prev.Cpu).TotalMilliseconds / (now - prev.At).TotalMilliseconds / cores * 100;
                        if (pct >= 1) list.Add((p.Id, p.ProcessName, pct));
                    }
                    _prev[p.Id] = (cpu, now);
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var gone in _prev.Keys.Where(k => !seen.Contains(k)).ToList()) _prev.Remove(gone);
            _last = list.OrderByDescending(x => x.Item3).Take(5).ToList();
        }
    }

    /// <summary>Busiest processes of the last second, excluding the game itself.</summary>
    public List<(string Name, double Cpu)> Top(int excludePid) =>
        _last.Where(p => p.Pid != excludePid).Select(p => (p.Name, p.Cpu)).ToList();

    public void Dispose() => _running = false;
}
