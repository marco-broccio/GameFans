using System.Management;

namespace GameFans.Core;

public sealed record DiskInfo(string Model, bool IsHdd, List<string> Letters);

/// <summary>
/// Which physical disk is which: model name (as LibreHardwareMonitor reports it),
/// HDD or SSD, and its drive letters. Read once from WMI.
/// </summary>
public static class DiskMap
{
    private static List<DiskInfo>? _disks;
    private static readonly object Gate = new();

    public static List<DiskInfo> Disks
    {
        get
        {
            lock (Gate) return _disks ??= Load();
        }
    }

    private static List<DiskInfo> Load()
    {
        var list = new List<DiskInfo>();
        try
        {
            // MediaType from the Storage namespace: 3 = HDD, 4 = SSD.
            var media = new Dictionary<int, int>();
            using (var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk"))
                foreach (ManagementObject o in q.Get())
                    if (int.TryParse(o["DeviceId"]?.ToString(), out var id)) media[id] = Convert.ToInt32(o["MediaType"] ?? 0);

            using var drives = new ManagementObjectSearcher("SELECT DeviceID, Index, Model FROM Win32_DiskDrive");
            foreach (ManagementObject d in drives.Get())
            {
                var index = Convert.ToInt32(d["Index"]);
                var letters = new List<string>();
                using var parts = new ManagementObjectSearcher($"ASSOCIATORS OF {{Win32_DiskDrive.DeviceID='{d["DeviceID"]}'}} WHERE AssocClass = Win32_DiskDriveToDiskPartition");
                foreach (ManagementObject p in parts.Get())
                {
                    using var logical = new ManagementObjectSearcher($"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{p["DeviceID"]}'}} WHERE AssocClass = Win32_LogicalDiskToPartition");
                    foreach (ManagementObject l in logical.Get()) letters.Add(l["DeviceID"]?.ToString() ?? "");
                }
                list.Add(new DiskInfo(d["Model"]?.ToString() ?? "", media.GetValueOrDefault(index) == 3, letters.Where(x => x.Length > 0).ToList()));
            }
        }
        catch (Exception ex) { Log.Write("Mappa dischi: " + ex.Message); }
        return list;
    }

    /// <summary>Disk matching a LibreHardwareMonitor storage name.</summary>
    public static DiskInfo? ByModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        return Disks.FirstOrDefault(d => d.Model.Contains(model, StringComparison.OrdinalIgnoreCase) || model.Contains(d.Model, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Disk holding a file path ("C:\Games\..." → the disk with C:).</summary>
    public static DiskInfo? ByPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length < 2 || path[1] != ':') return null;
        var letter = path[..2].ToUpperInvariant();
        return Disks.FirstOrDefault(d => d.Letters.Any(l => l.Equals(letter, StringComparison.OrdinalIgnoreCase)));
    }
}
