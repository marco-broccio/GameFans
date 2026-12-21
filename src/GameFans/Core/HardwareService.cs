using LibreHardwareMonitor.Hardware;

namespace GameFans.Core;

/// <summary>A fan the app can show and (if <see cref="CanControl"/>) drive.</summary>
public abstract class FanChannel
{
    public abstract string Id { get; }
    public abstract string DefaultName { get; }
    public abstract string HardwareName { get; }
    public abstract int Index { get; }
    public abstract bool IsGpu { get; }
    public virtual bool CanControl => true;
    public virtual double Min => 0;
    public virtual double Max => 100;
    public abstract double? Rpm { get; }
    /// <summary>True when the fan reports a usable speed signal (0 RPM included for GPU zero-fan mode).</summary>
    public abstract bool HasTach { get; }
    /// <summary>Duty cycle reported by the hardware when we are not driving it.</summary>
    public virtual double? ReportedPercent => null;

    public bool Controlled { get; private set; }
    public double? Applied { get; private set; }

    public string DefaultGroup => IsGpu ? "gpu" : Index == 0 ? "cpu" : "case";

    public virtual void Update() { }

    public void Set(double pct)
    {
        if (!CanControl) return;
        var v = Math.Clamp(pct, Min, Max);
        if (Controlled && Applied.HasValue && Math.Abs(Applied.Value - v) < 0.5) return;
        if (Write(v))
        {
            Controlled = true;
            Applied = v;
        }
    }

    public void Release()
    {
        if (!Controlled) return;
        try { WriteDefault(); } catch (Exception ex) { Log.Write($"Ripristino {Id}: {ex.Message}"); }
        Controlled = false;
        Applied = null;
    }

    protected abstract bool Write(double pct);
    protected abstract void WriteDefault();
}

/// <summary>Fan header or GPU fan controlled through LibreHardwareMonitor.</summary>
public sealed class LhmFanChannel : FanChannel
{
    private readonly ISensor _control;
    private readonly ISensor? _rpm;
    private bool _seenSpin;

    public LhmFanChannel(ISensor control, ISensor? rpm, int index)
    {
        _control = control;
        _rpm = rpm;
        Index = index;
    }

    public override string Id => _control.Identifier.ToString();
    public override string DefaultName => _control.Name;
    public override string HardwareName => _control.Hardware.Name;
    public override int Index { get; }
    public override bool IsGpu => _control.Hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;
    public override double Min => _control.Control?.MinSoftwareValue ?? 0;
    public override double Max => _control.Control?.MaxSoftwareValue ?? 100;
    public override double? Rpm => _rpm?.Value is float v && !float.IsNaN(v) ? Math.Round(v) : null;
    public override bool HasTach => _rpm != null && (IsGpu || _seenSpin);
    public override double? ReportedPercent => _control.Value is float v && !float.IsNaN(v) ? Math.Round(v, 1) : null;

    public override void Update()
    {
        if (Rpm > 0) _seenSpin = true;
    }

    protected override bool Write(double pct)
    {
        if (_control.Control == null) return false;
        _control.Control.SetSoftware((float)pct);
        return true;
    }

    protected override void WriteDefault() => _control.Control?.SetDefault();
}

/// <summary>Fan with a speed sensor but no software control: shown read-only.</summary>
public sealed class MonitorFanChannel : FanChannel
{
    private readonly ISensor _rpm;
    private bool _seenSpin;

    public MonitorFanChannel(ISensor rpm, int index)
    {
        _rpm = rpm;
        Index = index;
    }

    public override string Id => _rpm.Identifier.ToString();
    public override string DefaultName => _rpm.Name;
    public override string HardwareName => _rpm.Hardware.Name;
    public override int Index { get; }
    public override bool IsGpu => _rpm.Hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;
    public override bool CanControl => false;
    public override double? Rpm => _rpm.Value is float v && !float.IsNaN(v) ? Math.Round(v) : null;
    public override bool HasTach => IsGpu || _seenSpin;

    public override void Update()
    {
        if (Rpm > 0) _seenSpin = true;
    }

    protected override bool Write(double pct) => false;
    protected override void WriteDefault() { }
}

public sealed record TempSensor(string Id, string Name, string Hardware, string Kind, double? Value);

/// <summary>Wraps LibreHardwareMonitor and IGCL. Not thread safe: use only from the engine thread.</summary>
public sealed class HardwareService : IDisposable
{
    private readonly Computer _pc = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsStorageEnabled = true,
        IsMemoryEnabled = true,
    };
    private readonly IntelArcFans _arc = new();

    // Extra sensors for the overlay.
    public ISensor? GpuClock { get; private set; }
    public ISensor? GpuMemClock { get; private set; }
    public ISensor? VramUsed { get; private set; }
    public ISensor? VramTotal { get; private set; }
    public ISensor? GpuPowerPercent { get; private set; }
    public ISensor? CpuClockAvg { get; private set; }
    public ISensor? CpuMaxCoreLoad { get; private set; }
    public List<ISensor> CpuCoreClocks { get; } = new();
    public ISensor? RamUsed { get; private set; }
    public ISensor? RamAvailable { get; private set; }

    public List<FanChannel> Fans { get; } = new();
    public List<IHardware> Storages { get; } = new();
    public List<ISensor> Temperatures { get; } = new();
    public string MotherboardName { get; private set; } = "";
    public string CpuName { get; private set; } = "CPU";
    public string GpuName { get; private set; } = "GPU";
    public ISensor? CpuTemp { get; private set; }
    public ISensor? GpuTemp { get; private set; }
    public ISensor? CpuLoad { get; private set; }
    public ISensor? GpuLoad { get; private set; }
    public ISensor? CpuPower { get; private set; }
    public ISensor? GpuPower { get; private set; }
    public ISensor? GpuHotspot { get; private set; }
    public bool Opened { get; private set; }

    public void Open()
    {
        _pc.Open();
        Opened = true;
        UpdateSensors();
        Discover();
    }

    private static IEnumerable<IHardware> All(IEnumerable<IHardware> hw)
    {
        foreach (var h in hw)
        {
            yield return h;
            foreach (var s in All(h.SubHardware)) yield return s;
        }
    }

    private void UpdateSensors()
    {
        foreach (var h in All(_pc.Hardware)) h.Update();
    }

    public void Update()
    {
        UpdateSensors();
        foreach (var f in Fans) f.Update();
        CheckCpuSensors();
    }

    /// <summary>
    /// CPU temperature, clock and power need the PawnIO driver (load comes from Windows and works anyway).
    /// False when none of them has given a value after a few readings: the driver is missing or not responding.
    /// </summary>
    public bool? CpuSensorsReadable { get; private set; }
    private int _cpuChecks;

    private void CheckCpuSensors()
    {
        if (CpuSensorsReadable == true) return;
        static bool Pos(ISensor? s) => s?.Value is float v && !float.IsNaN(v) && v > 0;
        if (Pos(CpuTemp) || Pos(CpuPower) || Pos(CpuClockAvg) || CpuCoreClocks.Any(Pos))
        {
            if (CpuSensorsReadable == false) Log.Write("Sensori CPU di nuovo leggibili");
            CpuSensorsReadable = true;
            return;
        }
        if (++_cpuChecks == 5)
        {
            CpuSensorsReadable = false;
            Log.Write($"Sensori CPU non leggibili ({CpuName}): temperatura, frequenza e potenza a zero. {Driver.Describe()}");
        }
    }

    private static bool IsDiscreteGpu(IHardware h) =>
        h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd
        || (h.HardwareType == HardwareType.GpuIntel && h.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase));

    private void Discover()
    {
        Fans.Clear();
        Temperatures.Clear();
        Storages.Clear();
        CpuCoreClocks.Clear();
        var pairedRpm = new HashSet<string>();
        var rpmOnly = new List<ISensor>();

        // Prefer a discrete GPU for the dashboard; fall back to whatever GPU exists.
        var gpus = All(_pc.Hardware).Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
        var mainGpu = gpus.FirstOrDefault(IsDiscreteGpu) ?? gpus.FirstOrDefault();
        if (mainGpu != null) GpuName = mainGpu.Name;

        foreach (var h in All(_pc.Hardware))
        {
            if (h.HardwareType == HardwareType.Motherboard) MotherboardName = h.Name;
            if (h.HardwareType == HardwareType.Cpu) CpuName = h.Name;
            if (h.HardwareType == HardwareType.Storage) Storages.Add(h);

            foreach (var s in h.Sensors)
            {
                if (s.SensorType == SensorType.Temperature && !IsJunkTemp(s)) Temperatures.Add(s);

                if (s.SensorType == SensorType.Control && s.Control != null)
                {
                    var idStr = s.Identifier.ToString();
                    var idx = int.TryParse(idStr[(idStr.LastIndexOf('/') + 1)..], out var i) ? i : Fans.Count;
                    var rpmId = idStr.Replace("/control/", "/fan/");
                    var rpm = h.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Fan && x.Identifier.ToString() == rpmId);
                    if (rpm != null) pairedRpm.Add(rpmId);
                    Fans.Add(new LhmFanChannel(s, rpm, idx));
                }
                else if (s.SensorType == SensorType.Fan)
                {
                    rpmOnly.Add(s);
                }
            }

            if (h.HardwareType == HardwareType.Cpu)
            {
                CpuTemp ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Tctl"))
                          ?? h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Package"))
                          ?? h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature);
                CpuLoad ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "CPU Total");
                CpuPower ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("Package"));
                CpuClockAvg ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Clock && s.Name == "Cores (Average)");
                CpuMaxCoreLoad ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "CPU Core Max");
                CpuCoreClocks.AddRange(h.Sensors.Where(s => s.SensorType == SensorType.Clock && s.Name.StartsWith("Core #") && !s.Name.Contains("Effective")));
            }
            // Physical RAM (LibreHardwareMonitor also reports virtual memory as a separate device).
            if (h.HardwareType == HardwareType.Memory && !h.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
            {
                RamUsed ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Data && s.Name == "Memory Used");
                RamAvailable ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Data && s.Name == "Memory Available");
            }
        }

        if (mainGpu != null)
        {
            var ss = mainGpu.Sensors;
            GpuTemp = ss.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name == "GPU Core")
                      ?? ss.FirstOrDefault(s => s.SensorType == SensorType.Temperature && !IsJunkTemp(s));
            GpuHotspot = ss.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Hot Spot"));
            GpuLoad = ss.FirstOrDefault(s => s.SensorType == SensorType.Load && (s.Name == "GPU Core" || s.Name.Contains("3D")))
                      ?? ss.FirstOrDefault(s => s.SensorType == SensorType.Load);
            GpuPower = ss.FirstOrDefault(s => s.SensorType == SensorType.Power && (s.Name.Contains("Package") || s.Name.Contains("Total")))
                       ?? ss.FirstOrDefault(s => s.SensorType == SensorType.Power);
            GpuClock = ss.FirstOrDefault(s => s.SensorType == SensorType.Clock && s.Name == "GPU Core");
            GpuMemClock = ss.FirstOrDefault(s => s.SensorType == SensorType.Clock && s.Name == "GPU Memory");
            VramUsed = ss.FirstOrDefault(s => s.SensorType == SensorType.SmallData && s.Name == "GPU Memory Used")
                       ?? ss.FirstOrDefault(s => s.SensorType == SensorType.SmallData && s.Name == "D3D Dedicated Memory Used");
            VramTotal = ss.FirstOrDefault(s => s.SensorType == SensorType.SmallData && s.Name == "GPU Memory Total");
            GpuPowerPercent = ss.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "GPU Power");
        }

        // Intel Arc: control through IGCL (LibreHardwareMonitor only reads them).
        var arcGpu = gpus.FirstOrDefault(g => g.HardwareType == HardwareType.GpuIntel && g.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase));
        _arc.Open(arcGpu?.Name ?? "Intel Arc");
        Fans.AddRange(_arc.Fans);
        var arcFound = _arc.Fans.Count > 0;

        // Every remaining speed sensor is shown read-only.
        foreach (var s in rpmOnly)
        {
            if (pairedRpm.Contains(s.Identifier.ToString())) continue;
            if (arcFound && s.Hardware.HardwareType == HardwareType.GpuIntel) continue;
            var id = s.Identifier.ToString();
            var idx = int.TryParse(id[(id.LastIndexOf('/') + 1)..], out var i) ? i : 99;
            Fans.Add(new MonitorFanChannel(s, idx));
        }

        foreach (var f in Fans) f.Update();
        // Controllable first; then motherboard before GPU.
        Fans.Sort((a, b) =>
            a.CanControl != b.CanControl ? (a.CanControl ? -1 : 1)
            : a.IsGpu != b.IsGpu ? (a.IsGpu ? 1 : -1)
            : string.CompareOrdinal(a.Id, b.Id));

        Log.Write($"Hardware: {MotherboardName} | {CpuName} | {GpuName} | {Fans.Count(f => f.CanControl)} ventole comandabili, {Fans.Count(f => !f.CanControl)} in sola lettura");

        // Diagnostics: every CPU temperature sensor with its raw value, and the one the app uses.
        var cpuTemps = All(_pc.Hardware).Where(h => h.HardwareType == HardwareType.Cpu)
            .SelectMany(h => h.Sensors).Where(s => s.SensorType == SensorType.Temperature)
            .Select(s => $"{s.Name}={(s.Value is float v ? v.ToString("0.0") : "n/d")}");
        Log.Write($"Sensori temperatura CPU: {string.Join(" | ", cpuTemps)} | in uso: {CpuTemp?.Name ?? "nessuno"}");
    }

    private static bool IsJunkTemp(ISensor s) =>
        s.Name.Contains("Warning") || s.Name.Contains("Critical") || s.Name.Contains("Limit") || s.Name.Contains("Resolution");

    public IEnumerable<TempSensor> TempSnapshot() => Temperatures.Select(s => new TempSensor(
        s.Identifier.ToString(), s.Name, s.Hardware.Name, s.Hardware.HardwareType.ToString(),
        s.Value is float v && !float.IsNaN(v) ? Math.Round(v, 1) : null));

    public double? Read(string id)
    {
        var s = Temperatures.FirstOrDefault(x => x.Identifier.ToString() == id);
        return s?.Value is float v && !float.IsNaN(v) ? v : null;
    }

    public void ReleaseAll()
    {
        foreach (var f in Fans) f.Release();
    }

    public void Dispose()
    {
        if (!Opened) return;
        ReleaseAll();
        _arc.Dispose();
        try { _pc.Close(); } catch { }
        Opened = false;
    }
}
