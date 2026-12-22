using System.Collections.Concurrent;

namespace GameFans.Core;

public sealed record FanState(
    string Id, string Name, string DefaultName, string Hardware, string Group, bool Hidden,
    double? Rpm, double? Percent, bool Controlled, bool HasTach, bool Controllable, double Min, double Max, string Mode);

/// <summary>Extra readings used by the overlay.</summary>
public sealed record HwExtra(
    double? GpuClock, double? GpuMemClock, double? VramUsedMb, double? VramTotalMb, double? GpuPowerPercent, double? GpuFanPercent,
    double? CpuClock, double? RamUsedGb, double? RamTotalGb,
    double? CpuMaxCoreLoad = null, double? DiskActivity = null, string? BusiestDisk = null);

public sealed record ActiveInfo(string ProfileId, string ProfileName, string Color, string Reason, string? Game, string? GameExe);

public sealed record EngineState(
    bool HardwareOk, string? Error, string Motherboard,
    string CpuName, double? CpuTemp, double? CpuLoad, double? CpuPower,
    string GpuName, double? GpuTemp, double? GpuHotspot, double? GpuLoad, double? GpuPower,
    List<FanState> Fans, List<TempSensor> Sensors, ActiveInfo Active, List<string> RunningGames,
    bool Failsafe, bool ConflictGcc, string? Identify, PowerSnapshot? Power, HwExtra? Extra,
    bool? CpuSensorsOk = null);

/// <summary>
/// Owns the hardware on a dedicated thread. Resolves the active profile
/// (running game → its profile, otherwise the default profile) and drives the fans.
/// </summary>
public sealed class FanEngine : IDisposable
{
    private readonly SettingsStore _store;
    private readonly HardwareService _hw = new();
    private readonly PowerEstimator _power = new();
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private volatile bool _running = true;
    private readonly Dictionary<string, double> _ema = new();
    private DateTime _lastTick = DateTime.UtcNow;
    private int _tickCount;
    private HashSet<string> _runningExes = new(StringComparer.OrdinalIgnoreCase);
    private GameBinding? _activeGame;
    private DateTime _gameLastSeen;
    private string? _lastActiveKey;
    private string? _identifyId;
    private DateTime _identifyUntil;
    private string? _error;
    private bool _gccRunning;
    private bool _lowImpact;
    private volatile bool _endEnergy;

    public event Action<EngineState>? StateUpdated;
    public event Action<ActiveInfo, bool>? ActiveChanged;   // bool = triggered by game start

    public AppSettings Settings => _store.Current;

    /// <summary>Id of a profile that temporarily wins over games and default (stress test), or null.</summary>
    public Func<string?>? ProfileOverride { get; set; }

    /// <summary>True while a game is running and the user wants GameFans to stay out of the way.</summary>
    public Func<bool>? LowImpact { get; set; }

    public FanEngine(SettingsStore store)
    {
        _store = store;
        _thread = new Thread(Loop) { IsBackground = true, Name = "FanEngine", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    /// <summary>Run an action on the engine thread (all settings mutations go through here).</summary>
    public void Post(Action a)
    {
        if (!_queue.IsAddingCompleted) _queue.Add(a);
    }

    public Task<T> Invoke<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() => { try { tcs.SetResult(f()); } catch (Exception ex) { tcs.SetException(ex); } });
        return tcs.Task;
    }

    public void Identify(string fanId) => Post(() => { _identifyId = fanId; _identifyUntil = DateTime.UtcNow.AddSeconds(6); });

    public void ResetEnergyTrip() => Post(_power.Energy.ResetTrip);

    /// <summary>Windows is shutting down or logging off: the next start counts energy from zero.</summary>
    public void EndEnergySession() => _endEnergy = true;

    private void Loop()
    {
        try { _hw.Open(); }
        catch (Exception ex)
        {
            _error = "Impossibile accedere all'hardware: " + ex.Message + " (serve il driver PawnIO e i permessi di amministratore)";
            Log.Write(_error);
        }

        var next = DateTime.UtcNow;
        while (_running)
        {
            var wait = next - DateTime.UtcNow;
            if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
            if (_queue.TryTake(out var action, wait))
            {
                try { action(); } catch (Exception ex) { Log.Write("Comando fallito: " + ex); }
                continue;
            }
            try { Tick(); }
            catch (Exception ex) { Log.Write("Tick fallito: " + ex); }
            // In game the sensors are read every 2 s: fewer driver calls and process scans next to the game.
            var low = LowImpact?.Invoke() == true;
            _lowImpact = low;
            var priority = low ? ThreadPriority.Normal : ThreadPriority.AboveNormal;
            if (_thread.Priority != priority) _thread.Priority = priority;
            next = DateTime.UtcNow.AddMilliseconds(low ? 2000 : 1000);
        }

        if (_endEnergy) _power.Energy.EndSession(); else _power.Energy.Save();
        _hw.Dispose();
        Log.Write("Motore arrestato, ventole restituite al BIOS");
    }

    private double? Temp(string source)
    {
        double? raw = source switch
        {
            "virtual/cpu" => _hw.CpuTemp?.Value,
            "virtual/gpu" => _hw.GpuTemp?.Value,
            "virtual/max" => Max(_hw.CpuTemp?.Value, _hw.GpuTemp?.Value),
            _ => _hw.Read(source),
        };
        if (raw is null or double.NaN) return null;
        // Exponential smoothing avoids fans chasing short temperature spikes (Ryzen Tctl is spiky).
        if (_ema.TryGetValue(source, out var prev)) raw = prev + 0.35 * (raw.Value - prev);
        _ema[source] = raw.Value;
        return raw;

        static double? Max(float? a, float? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
    }

    public static double Eval(List<CurvePoint> pts, double t)
    {
        if (pts.Count == 0) return 100;
        var sorted = pts.OrderBy(p => p.T).ToList();
        if (t <= sorted[0].T) return sorted[0].P;
        if (t >= sorted[^1].T) return sorted[^1].P;
        for (var i = 1; i < sorted.Count; i++)
        {
            var a = sorted[i - 1]; var b = sorted[i];
            if (t <= b.T) return a.P + (b.P - a.P) * (t - a.T) / Math.Max(0.001, b.T - a.T);
        }
        return sorted[^1].P;
    }

    private string GroupOf(FanChannel f) =>
        Settings.FanGroups.TryGetValue(f.Id, out var g) ? g : f.DefaultGroup;

    private (Profile profile, string reason) Resolve()
    {
        var s = Settings;
        var now = DateTime.UtcNow;

        // Find the highest-priority running game (list order = priority).
        var running = s.Games.FirstOrDefault(g => g.Enabled && _runningExes.Contains(g.Exe));
        if (running != null)
        {
            _activeGame = running;
            _gameLastSeen = now;
        }
        else if (_activeGame != null && (now - _gameLastSeen).TotalSeconds > s.GameExitDelaySec)
        {
            _activeGame = null;
        }
        else if (_activeGame != null && !s.Games.Contains(_activeGame))
        {
            _activeGame = null;
        }

        if (ProfileOverride?.Invoke() is string id && s.Profiles.FirstOrDefault(p => p.Id == id) is Profile test)
            return (test, "test");

        if (_activeGame != null)
        {
            var gp = s.Profiles.FirstOrDefault(p => p.Id == _activeGame.ProfileId);
            if (gp != null) return (gp, "game");
        }
        var def = s.Profiles.FirstOrDefault(p => p.Id == s.DefaultProfileId) ?? s.Profiles.First(p => p.Id == "bios");
        return (def, "default");
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Clamp((now - _lastTick).TotalSeconds, 0.2, 3);
        _lastTick = now;
        _tickCount++;

        // Listing every process is the costliest part of a tick: in game, every third tick (about 6 s).
        if (_tickCount % (_lowImpact ? 3 : 2) == 1)
        {
            _runningExes = GameWatcher.RunningExeNames();
            _gccRunning = _runningExes.Contains("GCC.exe") || _runningExes.Contains("GigabyteControlCenter.exe");
        }

        var (profile, reason) = Resolve();
        var s = Settings;

        var fanStates = new List<FanState>();
        bool failsafe = false;
        if (_hw.Opened)
        {
            _hw.Update();
            var cpuT = _hw.CpuTemp?.Value;
            var gpuT = _hw.GpuTemp?.Value;
            failsafe = (cpuT >= s.FailsafeCpu) || (gpuT >= s.FailsafeGpu);
            if (_identifyId != null && now > _identifyUntil) _identifyId = null;

            foreach (var f in _hw.Fans)
            {
                var group = GroupOf(f);
                if (!f.CanControl)
                {
                    fanStates.Add(new FanState(
                        f.Id, s.FanLabels.GetValueOrDefault(f.Id) ?? DefaultLabel(f), f.DefaultName, f.HardwareName, group,
                        s.HiddenFans.Contains(f.Id), f.Rpm, f.ReportedPercent, false, f.HasTach, false, f.Min, f.Max, "readonly"));
                    continue;
                }

                var rule = profile.Fans.GetValueOrDefault(f.Id) ?? profile.Groups.GetValueOrDefault(group);
                double? target = null;
                var mode = rule?.Mode ?? FanMode.Bios;

                if (rule != null)
                {
                    target = rule.Mode switch
                    {
                        FanMode.Fixed => rule.Fixed,
                        FanMode.Curve => Temp(rule.Source) is double t ? Eval(rule.Points, t) : 70,
                        _ => null,
                    };
                }

                bool instant = false;
                if (failsafe) { target = 100; instant = true; }
                if (_identifyId == f.Id) { target = 100; instant = true; }

                try
                {
                    if (target is null)
                    {
                        f.Release();
                    }
                    else
                    {
                        var cur = f.Applied ?? target.Value;
                        var step = target.Value > cur ? s.RampUpPerSec * dt : s.RampDownPerSec * dt;
                        var v = instant ? target.Value : cur + Math.Clamp(target.Value - cur, -step, step);
                        f.Set(v);
                    }
                }
                catch (Exception ex) { Log.Write($"Controllo {f.Id} fallito: {ex.Message}"); }

                fanStates.Add(new FanState(
                    f.Id,
                    s.FanLabels.GetValueOrDefault(f.Id) ?? DefaultLabel(f),
                    f.DefaultName, f.HardwareName, group, s.HiddenFans.Contains(f.Id),
                    f.Rpm, f.Applied ?? f.ReportedPercent,
                    f.Controlled, f.HasTach, true,
                    f.Min, f.Max,
                    failsafe ? "failsafe" : _identifyId == f.Id ? "identify" : mode.ToString().ToLowerInvariant()));
            }
        }

        var active = new ActiveInfo(profile.Id, profile.Name, profile.Color, failsafe ? "failsafe" : reason,
            reason == "game" ? _activeGame?.Name : null, reason == "game" ? _activeGame?.Exe : null);
        var key = active.ProfileId + "|" + active.GameExe + "|" + active.Reason;
        if (key != _lastActiveKey)
        {
            var byGame = reason == "game" && _lastActiveKey != null;
            _lastActiveKey = key;
            Log.Write($"Profilo attivo: {active.ProfileName} ({active.Reason}{(active.Game != null ? ": " + active.Game : "")})");
            ActiveChanged?.Invoke(active, byGame);
        }

        var runningGames = s.Games.Where(g => _runningExes.Contains(g.Exe)).Select(g => g.Exe).ToList();

        // Unreadable CPU sensors report 0: show them as missing ("—"), not as 0 °C / 0 W.
        var cpuOk = _hw.CpuSensorsReadable;
        StateUpdated?.Invoke(new EngineState(
            _hw.Opened, _error, _hw.MotherboardName,
            _hw.CpuName, cpuOk == false ? null : R(_hw.CpuTemp?.Value), R(_hw.CpuLoad?.Value), cpuOk == false ? null : R(_hw.CpuPower?.Value),
            _hw.GpuName, R(_hw.GpuTemp?.Value), R(_hw.GpuHotspot?.Value), R(_hw.GpuLoad?.Value), R(_hw.GpuPower?.Value),
            fanStates, _hw.Opened ? _hw.TempSnapshot().ToList() : new(), active, runningGames, failsafe, _gccRunning, _identifyId,
            _hw.Opened ? _power.Compute(_hw, s.PsuEfficiency) : null,
            _hw.Opened ? Extra() : null, cpuOk));

        static double? R(float? v) => v is float x && !float.IsNaN(x) ? Math.Round(x, 1) : null;
    }

    private HwExtra Extra()
    {
        static double? V(LibreHardwareMonitor.Hardware.ISensor? s) => s?.Value is float v && !float.IsNaN(v) ? v : null;
        var gpuFans = _hw.Fans.Where(f => f.IsGpu && f.CanControl).Select(f => f.Applied ?? f.ReportedPercent).Where(p => p.HasValue).ToList();
        var cpuClock = V(_hw.CpuClockAvg);
        if (cpuClock is null or 0)
        {
            var cores = _hw.CpuCoreClocks.Select(V).Where(v => v > 0).ToList();
            cpuClock = cores.Count > 0 ? cores.Max() : null;
        }
        var ramUsed = V(_hw.RamUsed);
        var ramAvail = V(_hw.RamAvailable);
        // Busiest disk right now (loading / streaming / shader cache).
        double? disk = null; string? diskName = null;
        foreach (var d in _hw.Storages)
        {
            var act = V(d.Sensors.FirstOrDefault(s => s.SensorType == LibreHardwareMonitor.Hardware.SensorType.Load && s.Name.Contains("Activity")));
            if (act > (disk ?? -1)) { disk = act; diskName = d.Name; }
        }
        return new HwExtra(
            V(_hw.GpuClock), V(_hw.GpuMemClock), V(_hw.VramUsed), V(_hw.VramTotal), V(_hw.GpuPowerPercent),
            gpuFans.Count > 0 ? gpuFans.Average() : null,
            cpuClock, ramUsed, ramUsed + ramAvail,
            V(_hw.CpuMaxCoreLoad), disk, diskName);
    }

    private static string DefaultLabel(FanChannel f)
    {
        if (f.IsGpu) return f.DefaultName.Replace("GPU Fan", "GPU Ventola");
        if (!f.CanControl) return f.DefaultName;
        return f.Index == 0 ? "CPU Fan" : $"Sistema {f.Index}";
    }

    public void Dispose()
    {
        _running = false;
        _queue.CompleteAdding();
        if (_thread.IsAlive) _thread.Join(5000);
        if (_thread.IsAlive) _hw.ReleaseAll();
    }
}
