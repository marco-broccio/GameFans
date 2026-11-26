using System.Runtime.InteropServices;

namespace GameFans.Core;

/// <summary>
/// Minimal binding to the Intel Graphics Control Library (ControlLib.dll, shipped with the Intel
/// graphics driver). LibreHardwareMonitor only reads Arc fan speeds; this adds fan control.
/// Layouts follow igcl_api.h (x64, natural alignment).
/// </summary>
internal static class Igcl
{
    private const string Dll = "ControlLib.dll";
    public const uint Success = 0;

    public const int UnitsRpm = 0;
    public const int UnitsPercent = 1;
    public const int ModeDefault = 0;
    public const int ModeFixed = 1;
    public const int ModeTable = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct InitArgs
    {
        public uint Size;
        public byte Version;
        public uint AppVersion;
        public uint Flags;
        public uint SupportedVersion;
        public Guid ApplicationUid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FanProperties
    {
        public uint Size;
        public byte Version;
        public byte CanControl;
        public uint SupportedModes;
        public uint SupportedUnits;
        public int MaxRpm;
        public int MaxPoints;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FanSpeed
    {
        public uint Size;
        public byte Version;
        public int Speed;
        public int Units;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FanTempSpeed
    {
        public uint Size;
        public byte Version;
        public uint Temperature;
        public FanSpeed Speed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FanSpeedTable
    {
        public uint Size;
        public byte Version;
        public int NumPoints;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public FanTempSpeed[] Table;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlInit(ref InitArgs args, out IntPtr api);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlClose(IntPtr api);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlEnumerateDevices(IntPtr api, ref uint count, [In, Out] IntPtr[]? devices);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlEnumFans(IntPtr device, ref uint count, [In, Out] IntPtr[]? fans);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlFanGetProperties(IntPtr fan, ref FanProperties props);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlFanGetState(IntPtr fan, int units, out int speed);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlFanSetDefaultMode(IntPtr fan);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlFanSetFixedSpeedMode(IntPtr fan, ref FanSpeed speed);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint ctlFanSetSpeedTableMode(IntPtr fan, ref FanSpeedTable table);

    public static FanSpeed Speed(int value, int units) =>
        new() { Size = (uint)Marshal.SizeOf<FanSpeed>(), Speed = value, Units = units };
}

/// <summary>Owns the IGCL session and the Arc fan handles.</summary>
public sealed class IntelArcFans : IDisposable
{
    private IntPtr _api;
    public List<ArcFanChannel> Fans { get; } = new();

    public void Open(string gpuName)
    {
        try
        {
            var args = new Igcl.InitArgs
            {
                Size = (uint)Marshal.SizeOf<Igcl.InitArgs>(),
                AppVersion = (1u << 16) | 1u,   // CTL_IMPL_VERSION 1.1
                Flags = 1,                      // CTL_INIT_FLAG_USE_LEVEL_ZERO (required for fan APIs)
                ApplicationUid = new Guid("6f0c3d4e-8b2a-4f7e-9a51-6d2e8c1b7a90"),
            };
            if (Igcl.ctlInit(ref args, out _api) != Igcl.Success || _api == IntPtr.Zero) return;

            uint devCount = 0;
            if (Igcl.ctlEnumerateDevices(_api, ref devCount, null) != Igcl.Success || devCount == 0) return;
            var devices = new IntPtr[devCount];
            if (Igcl.ctlEnumerateDevices(_api, ref devCount, devices) != Igcl.Success) return;

            var gpuIndex = 0;
            foreach (var dev in devices.Take((int)devCount))
            {
                uint fanCount = 0;
                // Integrated GPUs report no fans.
                if (Igcl.ctlEnumFans(dev, ref fanCount, null) != Igcl.Success || fanCount == 0) continue;
                var fans = new IntPtr[fanCount];
                if (Igcl.ctlEnumFans(dev, ref fanCount, fans) != Igcl.Success) continue;

                for (var i = 0; i < fanCount; i++)
                {
                    var props = new Igcl.FanProperties { Size = (uint)Marshal.SizeOf<Igcl.FanProperties>() };
                    if (Igcl.ctlFanGetProperties(fans[i], ref props) != Igcl.Success) continue;
                    Fans.Add(new ArcFanChannel(fans[i], props, gpuName, gpuIndex, i));
                }
                gpuIndex++;
            }
            Log.Write($"Intel Arc: {Fans.Count} ventole (" + string.Join(", ", Fans.Select(f => f.Describe())) + ")");
        }
        catch (DllNotFoundException) { /* no Intel graphics driver */ }
        catch (EntryPointNotFoundException ex) { Log.Write("IGCL non compatibile: " + ex.Message); }
        catch (Exception ex) { Log.Write("Intel Arc: " + ex.Message); }
    }

    public void Dispose()
    {
        foreach (var f in Fans) f.Release();
        if (_api != IntPtr.Zero)
        {
            try { Igcl.ctlClose(_api); } catch { }
            _api = IntPtr.Zero;
        }
    }
}

public sealed class ArcFanChannel : FanChannel
{
    private readonly IntPtr _handle;
    private readonly Igcl.FanProperties _props;
    private double? _rpm;

    internal ArcFanChannel(IntPtr handle, Igcl.FanProperties props, string gpuName, int gpu, int index)
    {
        _handle = handle;
        _props = props;
        Id = $"/intel-arc/{gpu}/control/{index}";
        DefaultName = $"GPU Fan {index + 1}";
        HardwareName = gpuName;
        Index = index;
    }

    public override string Id { get; }
    public override string DefaultName { get; }
    public override string HardwareName { get; }
    public override int Index { get; }
    public override bool IsGpu => true;

    private bool Supports(int mode) => (_props.SupportedModes & (1u << mode)) != 0;
    private bool SupportsUnit(int unit) => (_props.SupportedUnits & (1u << unit)) != 0;

    public override bool CanControl =>
        _props.CanControl != 0 && (Supports(Igcl.ModeFixed) || (Supports(Igcl.ModeTable) && _props.MaxPoints >= 2));

    public string Describe() =>
        $"{DefaultName}: controllo={(_props.CanControl != 0)}, modi=0x{_props.SupportedModes:X}, unità=0x{_props.SupportedUnits:X}, maxRPM={_props.MaxRpm}, punti={_props.MaxPoints}";

    public override double? Rpm => _rpm;
    public override bool HasTach => _rpm.HasValue;

    public override void Update()
    {
        try { _rpm = Igcl.ctlFanGetState(_handle, Igcl.UnitsRpm, out var s) == Igcl.Success && s >= 0 ? s : null; }
        catch { _rpm = null; }
    }

    private Igcl.FanSpeed SpeedFor(double pct)
    {
        if (SupportsUnit(Igcl.UnitsPercent) || _props.MaxRpm <= 0)
            return Igcl.Speed((int)Math.Round(pct), Igcl.UnitsPercent);
        return Igcl.Speed((int)Math.Round(pct / 100 * _props.MaxRpm), Igcl.UnitsRpm);
    }

    protected override bool Write(double pct)
    {
        var speed = SpeedFor(pct);
        if (Supports(Igcl.ModeFixed))
            return Igcl.ctlFanSetFixedSpeedMode(_handle, ref speed) == Igcl.Success;

        // Table-only cards (most Arc boards): a flat table behaves like a fixed speed.
        var points = Math.Clamp(_props.MaxPoints, 2, 32);
        var table = new Igcl.FanSpeedTable
        {
            Size = (uint)Marshal.SizeOf<Igcl.FanSpeedTable>(),
            NumPoints = points,
            Table = new Igcl.FanTempSpeed[32],
        };
        for (var i = 0; i < points; i++)
        {
            table.Table[i] = new Igcl.FanTempSpeed
            {
                Size = (uint)Marshal.SizeOf<Igcl.FanTempSpeed>(),
                Temperature = (uint)(25 + i * 75 / (points - 1)),
                Speed = speed,
            };
        }
        return Igcl.ctlFanSetSpeedTableMode(_handle, ref table) == Igcl.Success;
    }

    protected override void WriteDefault() => Igcl.ctlFanSetDefaultMode(_handle);
}
