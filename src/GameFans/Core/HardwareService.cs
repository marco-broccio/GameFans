using LibreHardwareMonitor.Hardware;

namespace GameFans.Core;

/// <summary>One controllable fan header / GPU fan.</summary>
public sealed class FanChannel
{
    public required string Id { get; init; }
    public required string DefaultName { get; init; }
    public required string HardwareName { get; init; }
    public required HardwareType HardwareType { get; init; }
    public required ISensor Control { get; init; }
    public ISensor? Rpm { get; init; }
    public int Index { get; init; }

    public bool Controlled { get; private set; }
    public double? Applied { get; private set; }

    public bool IsGpu => HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;
    public string DefaultGroup => IsGpu ? "gpu" : Index == 0 ? "cpu" : "case";
    public double Min => Control.Control?.MinSoftwareValue ?? 0;
    public double Max => Control.Control?.MaxSoftwareValue ?? 100;

    public void Set(double pct)
    {
        if (Control.Control == null) return;
        var v = Math.Clamp(pct, Min, Max);
        if (Controlled && Applied.HasValue && Math.Abs(Applied.Value - v) < 0.5) return;
        Control.Control.SetSoftware((float)v);
        Controlled = true;
        Applied = v;
    }

    public void Release()
    {
        if (!Controlled) return;
        try { Control.Control?.SetDefault(); } catch (Exception ex) { Log.Write($"SetDefault {Id}: {ex.Message}"); }
        Controlled = false;
        Applied = null;
    }
}

public sealed record TempSensor(string Id, string Name, string Hardware, string Kind, double? Value);

/// <summary>Wraps LibreHardwareMonitor. Not thread safe: use only from the engine thread.</summary>
public sealed class HardwareService : IDisposable
{
    private readonly Computer _pc = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsStorageEnabled = true,
    };

    public List<FanChannel> Fans { get; } = new();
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
        Update();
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

    public void Update()
    {
        foreach (var h in All(_pc.Hardware)) h.Update();
    }

    private void Discover()
    {
        Fans.Clear();
        Temperatures.Clear();
        foreach (var h in All(_pc.Hardware))
        {
            switch (h.HardwareType)
            {
                case HardwareType.Motherboard: MotherboardName = h.Name; break;
                case HardwareType.Cpu: CpuName = h.Name; break;
                case HardwareType.GpuNvidia or HardwareType.GpuAmd: GpuName = h.Name; break;
            }

            foreach (var s in h.Sensors)
            {
                if (s.SensorType == SensorType.Temperature && !IsJunkTemp(s)) Temperatures.Add(s);

                if (s.SensorType == SensorType.Control && s.Control != null)
                {
                    var idStr = s.Identifier.ToString();
                    var idx = int.TryParse(idStr[(idStr.LastIndexOf('/') + 1)..], out var i) ? i : Fans.Count;
                    var rpmId = idStr.Replace("/control/", "/fan/");
                    var rpm = h.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Fan && x.Identifier.ToString() == rpmId);
                    Fans.Add(new FanChannel
                    {
                        Id = idStr,
                        DefaultName = s.Name,
                        HardwareName = h.Name,
                        HardwareType = h.HardwareType,
                        Control = s,
                        Rpm = rpm,
                        Index = idx,
                    });
                }
            }

            if (h.HardwareType == HardwareType.Cpu)
            {
                CpuTemp ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Tctl"))
                          ?? h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Package"))
                          ?? h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature);
                CpuLoad ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "CPU Total");
                CpuPower ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("Package"));
            }
            if (h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd)
            {
                GpuTemp ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name == "GPU Core")
                          ?? h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature);
                GpuHotspot ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Hot Spot"));
                GpuLoad ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "GPU Core");
                GpuPower ??= h.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("Package"));
            }
        }
        // Motherboard headers first, then GPU.
        Fans.Sort((a, b) => a.IsGpu != b.IsGpu ? (a.IsGpu ? 1 : -1) : string.CompareOrdinal(a.Id, b.Id));
        Log.Write($"Hardware: {MotherboardName} | {CpuName} | {GpuName} | {Fans.Count} canali ventola");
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
        try { _pc.Close(); } catch { }
        Opened = false;
    }
}
