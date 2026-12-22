using System.Management;
using LibreHardwareMonitor.Hardware;

namespace GameFans.Core;

public sealed record PowerItem(string Key, string Name, double Watts, bool Measured, string Detail);

public sealed record PowerSnapshot(List<PowerItem> Items, double DcTotal, double WallEstimate, double PsuEfficiency,
    double SessionWh, double SessionSec, double TripWh, double TripSec);

/// <summary>
/// System power picture. CPU and GPU come from their sensors; the rest has no sensor on a
/// desktop board, so it is estimated from typical figures and the current activity.
/// </summary>
public sealed class PowerEstimator
{
    private readonly (int count, string type) _ram = DetectRam();
    public EnergyMeter Energy { get; } = new();

    /// <summary>Idle and active watts published by the makers for specific drive models.</summary>
    private static readonly (string model, double idle, double active)[] KnownDrives =
    {
        ("WD10EZEX", 6.1, 6.8),
        ("ST1000DM010", 4.6, 5.3),
        ("970 EVO Plus 500GB", 0.03, 5.8),
    };

    private static (int, string) DetectRam()
    {
        try
        {
            using var q = new ManagementObjectSearcher("SELECT SMBIOSMemoryType FROM Win32_PhysicalMemory");
            var types = q.Get().Cast<ManagementObject>().Select(o => Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0)).ToList();
            var type = types.FirstOrDefault() switch { 34 => "DDR5", 26 => "DDR4", 24 => "DDR3", _ => "RAM" };
            return (types.Count, type);
        }
        catch { return (2, "RAM"); }
    }

    /// <param name="psuEfficiencyPercent">User setting, 90 = typical 80 PLUS Gold at mid load.</param>
    public PowerSnapshot Compute(HardwareService hw, int psuEfficiencyPercent = 90)
    {
        var PsuEfficiency = Math.Clamp(psuEfficiencyPercent, 50, 99) / 100.0;
        var items = new List<PowerItem>();
        double? Val(ISensor? s) => s?.Value is float v && !float.IsNaN(v) && v >= 0 ? v : null;

        var cpu = Val(hw.CpuPower);
        var cpuLoad = Val(hw.CpuLoad) ?? 0;
        // AMD/Intel package power; fall back to a load-based guess if the sensor is missing.
        items.Add(cpu is double c
            ? new PowerItem("cpu", "Processore", c, true, hw.CpuName)
            : new PowerItem("cpu", "Processore", 25 + cpuLoad, false, hw.CpuName));

        var gpu = Val(hw.GpuPower);
        var gpuLoad = Val(hw.GpuLoad) ?? 0;
        items.Add(gpu is double g
            ? new PowerItem("gpu", "Scheda video", g, true, hw.GpuName)
            : new PowerItem("gpu", "Scheda video", 20 + gpuLoad * 2, false, hw.GpuName));

        // Board: chipset + base + VRM losses (~10% of what the CPU draws).
        var board = 15 + 0.10 * items[0].Watts;
        items.Add(new PowerItem("board", "Scheda madre", board, false, "chipset, VRM, USB, audio, rete"));

        var perDimm = _ram.type switch { "DDR5" => 4.0, "DDR4" => 3.0, _ => 3.5 };
        var ram = _ram.count * perDimm * (0.8 + 0.2 * cpuLoad / 100);
        items.Add(new PowerItem("ram", "Memoria", ram, false, $"{_ram.count} × {_ram.type}"));

        double storage = 0;
        var nvme = 0; var ssd = 0; var hdd = 0; var known = 0;
        foreach (var d in hw.Storages)
        {
            var id = d.Identifier.ToString();
            var activity = (d.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name.Contains("Activity"))?.Value ?? 0) / 100.0;
            // Generic figures for models not in the table.
            double idle, active;
            if (id.Contains("nvme")) { nvme++; (idle, active) = (0.5, 5.5); }
            else if (id.Contains("ssd")) { ssd++; (idle, active) = (0.3, 2.5); }
            else { hdd++; (idle, active) = (4.5, 6.0); }
            var model = KnownDrives.FirstOrDefault(k => d.Name.Contains(k.model, StringComparison.OrdinalIgnoreCase));
            if (model.model != null) { known++; (idle, active) = (model.idle, model.active); }
            storage += idle + (active - idle) * Math.Clamp(activity, 0, 1);
        }
        if (nvme + ssd + hdd > 0)
            items.Add(new PowerItem("storage", "Archiviazione", storage, false,
                string.Join(" · ", new[] { nvme > 0 ? $"{nvme} NVMe" : null, ssd > 0 ? $"{ssd} SSD" : null, hdd > 0 ? $"{hdd} HDD" : null }.Where(x => x != null))
                    + (known > 0 ? $" · {known} su {nvme + ssd + hdd} da scheda tecnica" : "")));

        // Case/CPU fans: GPU fans are already inside the GPU board power.
        double fans = 0; var spinning = 0;
        foreach (var f in hw.Fans.Where(f => !f.IsGpu && f.Rpm > 0))
        {
            spinning++;
            var k = Math.Min(1.0, f.Rpm!.Value / 2200.0);
            fans += 0.4 + 2.6 * k * k * k;    // fan power grows with the cube of speed
        }
        if (spinning > 0) items.Add(new PowerItem("fans", "Ventole", fans, false, $"{spinning} in rotazione"));

        items.Add(new PowerItem("other", "Periferiche USB e RGB", 6, false, "stima fissa"));

        var dc = items.Sum(i => i.Watts);
        var wall = dc / PsuEfficiency;

        Energy.Add(wall);

        return new PowerSnapshot(
            items.Select(i => i with { Watts = Math.Round(i.Watts, 1) }).ToList(),
            Math.Round(dc, 1), Math.Round(wall, 1), PsuEfficiency,
            Math.Round(Energy.SessionWh, 2), Math.Round(Energy.SessionSec), Math.Round(Energy.TripWh, 2), Math.Round(Energy.TripSec));
    }
}
