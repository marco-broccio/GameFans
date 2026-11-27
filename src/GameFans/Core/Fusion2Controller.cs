using System.Text;
using HidSharp;
using HidSharp.Reports;

namespace GameFans.Core;

/// <summary>A lighting zone of the controller.</summary>
/// <param name="EffectLed">LED index for hardware effects (header 0x20+index, mask 1&lt;&lt;index).</param>
/// <param name="DirectHeader">Per-LED header for addressable strips (0x58, 0x59...), 0 for 12V RGB.</param>
/// <param name="Channel">Addressable channel (LED count slot and built-in effect bit), -1 for 12V RGB.</param>
public sealed record RgbZone(string Id, string Name, bool Addressable, int EffectLed, byte DirectHeader, int Channel, int MaxLeds);

/// <summary>
/// Gigabyte RGB Fusion 2 USB controller (ITE IT5702 / IT8297, VID 0x048D) over HID feature reports.
/// Protocol facts cross-checked with OpenRGB's reverse engineering.
/// Deliberately never sends the commands that write the controller's flash
/// (0x5E save, 0x47 0x01 persistent lighting, 0x33 calibration): every change is lost at power-off.
/// </summary>
public sealed class Fusion2Controller : IDisposable
{
    private const byte ReportId = 0xCC;
    private const int Vid = 0x048D;
    private static readonly int[] Pids = { 0x5702, 0x8297, 0x5711, 0x8950 };

    private readonly HidStream _stream;
    private readonly int _reportLength;
    private byte _builtinMask;
    private bool _builtinMaskKnown;
    private readonly int[] _ledCounts = new int[6];

    public int ProductId { get; }
    public string Product { get; private set; } = "";
    public string Firmware { get; private set; } = "";
    public byte DeviceNum { get; private set; }
    public byte SupportFlags { get; private set; }
    public uint ChipId { get; private set; }
    public uint[] StripByteOrder { get; } = new uint[2];
    public List<RgbZone> Zones { get; private set; } = new();

    private Fusion2Controller(HidStream stream, int reportLength, int pid)
    {
        _stream = stream;
        _reportLength = reportLength;
        ProductId = pid;
        _stream.ReadTimeout = 1000;
        _stream.WriteTimeout = 1000;
    }

    /// <summary>Finds the lighting interface (usage page 0xFF89, usage 0xCC) and opens it.</summary>
    public static Fusion2Controller? Open(string boardName, out string? error)
    {
        error = null;
        foreach (var dev in DeviceList.Local.GetHidDevices(Vid).Where(d => Pids.Contains(d.ProductID)))
        {
            try
            {
                if (!IsLightingInterface(dev)) continue;
                var len = dev.GetMaxFeatureReportLength();
                if (len < 64) continue;
                if (!dev.TryOpen(out var stream)) { error = "Il controller RGB è occupato da un altro programma (es. GIGABYTE Control Center)."; continue; }
                var c = new Fusion2Controller(stream, len, dev.ProductID);
                c.Initialize(boardName);
                return c;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Write("RGB: apertura controller fallita: " + ex.Message);
            }
        }
        error ??= "Nessun controller RGB Fusion 2 trovato.";
        return null;
    }

    private static bool IsLightingInterface(HidDevice dev)
    {
        try
        {
            var rd = dev.GetReportDescriptor();
            return rd.DeviceItems.Any(i => i.Usages.GetAllValues().Contains(0xFF8900CCu));
        }
        catch
        {
            // Descriptor not readable: fall back to the report size.
            return dev.GetMaxFeatureReportLength() >= 64;
        }
    }

    // ---------- low level ----------

    private void Send(params byte[] payload)
    {
        var buf = new byte[_reportLength];
        buf[0] = ReportId;
        Array.Copy(payload, 0, buf, 1, Math.Min(payload.Length, buf.Length - 1));
        _stream.SetFeature(buf);
    }

    private void SendRaw(byte[] packet64)
    {
        var buf = new byte[_reportLength];
        Array.Copy(packet64, buf, Math.Min(packet64.Length, buf.Length));
        buf[0] = ReportId;
        _stream.SetFeature(buf);
    }

    private byte[] Query(byte command)
    {
        Send(command, 0x00);
        var buf = new byte[_reportLength];
        buf[0] = ReportId;
        _stream.GetFeature(buf);
        return buf;
    }

    // ---------- init ----------

    private void Initialize(string boardName)
    {
        var info = Query(0x60);
        // Device info reply (offsets from the report start, report id at 0).
        DeviceNum = info[2];
        Firmware = $"{info[4]}.{info[5]}.{info[6]}.{info[7]}";
        SupportFlags = info[11];
        Product = Encoding.ASCII.GetString(info, 12, 28).TrimEnd('\0', ' ');
        StripByteOrder[0] = BitConverter.ToUInt32(info, 44);
        StripByteOrder[1] = BitConverter.ToUInt32(info, 48);
        ChipId = BitConverter.ToUInt32(info, 56);

        if ((SupportFlags & 0x02) != 0) Send(0x48, 0x00);   // lamp array off
        Reset();
        Send(0x31, 0x00);                                   // audio "beat" mode off

        Zones = LayoutFor(boardName);
        Log.Write($"RGB: {Product} fw {Firmware} pid 0x{ProductId:X4} chip 0x{ChipId:X8}, zone: {string.Join(", ", Zones.Select(z => z.Name))}");
    }

    private void Reset()
    {
        for (var led = 0; led < 8; led++) SendRaw(EffectPacket(led, 0, 0, 0, default));
        Send(0x28, 0xFF, 0x00);
    }

    /// <summary>Zone layout. B650 EAGLE matches OpenRGB's table; other boards get the generic IT5702 layout.</summary>
    private static List<RgbZone> LayoutFor(string board)
    {
        var b = board.ToUpperInvariant();
        if (b.Contains("B650 EAGLE"))
        {
            return new()
            {
                new("argb1", "ARGB_V2_1 / ARGB_V2_3", true, 5, 0x58, 0, 256),
                new("argb2", "ARGB_V2_2", true, 6, 0x59, 1, 256),
                new("ledc", "LED_C (RGB 12V)", false, 4, 0, -1, 1),
            };
        }
        return new()
        {
            new("argb1", "D_LED1", true, 5, 0x58, 0, 1024),
            new("argb2", "D_LED2", true, 6, 0x59, 1, 1024),
            new("led1", "LED 1", false, 0, 0, -1, 1),
            new("led2", "LED 2", false, 1, 0, -1, 1),
            new("led3", "LED 3", false, 2, 0, -1, 1),
            new("led4", "LED 4", false, 3, 0, -1, 1),
            new("led5", "LED 5", false, 4, 0, -1, 1),
            new("led8", "LED 8", false, 7, 0, -1, 1),
        };
    }

    // ---------- hardware effects ----------

    public enum Effect : byte { Off = 0, Static = 1, Pulse = 2, Flash = 3, ColorCycle = 4 }

    private static byte[] EffectPacket(int led, byte effect, byte brightness, ushort p0, (ushort p1, ushort p2, ushort p3, byte a0, byte a1, byte a2, byte a3, Color color) x)
    {
        var p = new byte[64];
        p[0] = ReportId;
        p[1] = (byte)(0x20 + led);
        BitConverter.GetBytes(1u << led).CopyTo(p, 2);   // zone0 mask
        p[11] = effect;
        p[12] = brightness;                               // max brightness
        p[13] = 0;                                        // min brightness
        // color0 = 0x00RRGGBB little endian
        p[14] = x.color.B; p[15] = x.color.G; p[16] = x.color.R; p[17] = 0;
        BitConverter.GetBytes(p0).CopyTo(p, 22);
        BitConverter.GetBytes(x.p1).CopyTo(p, 24);
        BitConverter.GetBytes(x.p2).CopyTo(p, 26);
        BitConverter.GetBytes(x.p3).CopyTo(p, 28);
        p[30] = x.a0; p[31] = x.a1; p[32] = x.a2; p[33] = x.a3;
        return p;
    }

    /// <summary>Runs a built-in effect on a zone.</summary>
    /// <param name="speed">0 (fast) – 9 (slow), the controller's native scale.</param>
    /// <param name="brightness">0–100 %.</param>
    public void SetHardwareEffect(RgbZone zone, string mode, Color color, int brightness, int speed)
    {
        if (zone.Addressable) SetBuiltin(zone.Channel, enabled: true);
        speed = Math.Clamp(speed, 0, 9);
        var bri = (byte)Math.Round(Math.Clamp(brightness, 0, 100) * 2.55);
        byte[] pkt = mode switch
        {
            "off" => EffectPacket(zone.EffectLed, (byte)Effect.Static, 0, 0, (0, 0, 0, 0, 0, 0, 0, Color.Black)),
            "static" => EffectPacket(zone.EffectLed, (byte)Effect.Static, bri, 0, (0, 0, 0, 0, 0, 0, 0, color)),
            "breathing" => Pulse(zone, color, brightness, speed),
            "flash" => EffectPacket(zone.EffectLed, (byte)Effect.Flash, bri, 100, (100, (ushort)(speed * 200 + 700), 0, 0, 0, 0, 0, color)),
            "doubleflash" => EffectPacket(zone.EffectLed, (byte)Effect.Flash, bri, 100, (100, (ushort)(speed * 200 + 700), 0, 0, 1, 2, 0, color)),
            "cycle" => Cycle(zone, bri, speed),
            _ => EffectPacket(zone.EffectLed, (byte)Effect.Static, bri, 0, (0, 0, 0, 0, 0, 0, 0, color)),
        };
        SendRaw(pkt);
        Send(0x28, (byte)(1 << zone.EffectLed), (byte)((1 << zone.EffectLed) >> 8));
    }

    private static byte[] Pulse(RgbZone zone, Color color, int brightness, int speed)
    {
        // Breathing misbehaves above 100 on this controller (OpenRGB caps it the same way).
        var bri = (byte)Math.Clamp(brightness, 0, 100);
        var period = (ushort)(speed <= 6 ? 400 + speed * 100 : 1000 + (speed - 6) * 200);
        return EffectPacket(zone.EffectLed, (byte)Effect.Pulse, bri, period, (period, 200, 0, 0, 0, 0, 0, color));
    }

    private static byte[] Cycle(RgbZone zone, byte bri, int speed)
    {
        var period = (ushort)(speed * 100 + 300 + (speed > 8 ? 1300 * (speed - 8) : 0));
        return EffectPacket(zone.EffectLed, (byte)Effect.ColorCycle, bri, period, ((ushort)(period - 200), 0, 0, 7, 0, 0, 0, Color.Red));
    }

    // ---------- direct (per-LED) mode for addressable headers ----------

    /// <summary>Enables or disables the controller's built-in effect on an addressable channel.</summary>
    private void SetBuiltin(int channel, bool enabled)
    {
        var bit = (byte)(channel switch { 0 => 0x01, 1 => 0x02, 2 => 0x08, 3 => 0x10, _ => 0 });
        if (bit == 0) return;
        var mask = enabled ? (byte)(_builtinMask & ~bit) : (byte)(_builtinMask | bit);   // set bit = built-in disabled
        if (_builtinMaskKnown && mask == _builtinMask) return;
        _builtinMask = mask;
        _builtinMaskKnown = true;
        Send(0x32, mask);
        Thread.Sleep(50);
    }

    public void SetLedCount(RgbZone zone, int count)
    {
        if (zone.Channel < 0 || zone.Channel > 5 || _ledCounts[zone.Channel] == count) return;
        _ledCounts[zone.Channel] = count;
        static byte Code(int n) => n <= 0 ? (byte)0 : n <= 32 ? (byte)0 : n <= 64 ? (byte)1 : n <= 256 ? (byte)2 : n <= 512 ? (byte)3 : (byte)4;
        Send(0x34,
            (byte)((Code(_ledCounts[1]) << 4) | Code(_ledCounts[0])),
            (byte)((Code(_ledCounts[3]) << 4) | Code(_ledCounts[2])),
            (byte)((Code(_ledCounts[5]) << 4) | Code(_ledCounts[4])));
        Thread.Sleep(20);
    }

    /// <summary>Byte positions of R, G, B inside each LED triple, from the controller's calibration.</summary>
    private (int r, int g, int b) ByteOrder(RgbZone zone)
    {
        var cal = zone.Channel is 0 or 1 ? StripByteOrder[zone.Channel] : 0;
        int r = (int)((cal >> 16) & 0xFF), g = (int)((cal >> 8) & 0xFF), b = (int)(cal & 0xFF);
        var valid = (cal >> 24) == 0 && r < 3 && g < 3 && b < 3 && r != g && g != b && r != b;
        return valid ? (r, g, b) : (1, 0, 2);   // GRB: the usual order of WS2812 strips
    }

    /// <summary>Streams per-LED colors to an addressable header (19 LEDs per report).</summary>
    public void SetDirect(RgbZone zone, IReadOnlyList<Color> leds)
    {
        if (!zone.Addressable) return;
        SetBuiltin(zone.Channel, enabled: false);
        var (ro, go, bo) = ByteOrder(zone);
        for (var start = 0; start < leds.Count; start += 19)
        {
            var n = Math.Min(19, leds.Count - start);
            var p = new byte[64];
            p[0] = ReportId;
            p[1] = zone.DirectHeader;
            BitConverter.GetBytes((ushort)(start * 3)).CopyTo(p, 2);
            p[4] = (byte)(n * 3);
            for (var i = 0; i < n; i++)
            {
                var c = leds[start + i];
                var o = 5 + i * 3;
                p[o + ro] = c.R; p[o + go] = c.G; p[o + bo] = c.B;
            }
            SendRaw(p);
        }
    }

    /// <summary>Single-color update for 12V RGB zones during animated effects.</summary>
    public void SetSolid(RgbZone zone, Color color)
    {
        SendRaw(EffectPacket(zone.EffectLed, (byte)Effect.Static, 255, 0, (0, 0, 0, 0, 0, 0, 0, color)));
        Send(0x28, (byte)(1 << zone.EffectLed), (byte)((1 << zone.EffectLed) >> 8));
    }

    /// <summary>After another program (Windows Dynamic Lighting) drove the LEDs: turn its lamp-array mode off again.</summary>
    public void Reacquire()
    {
        if ((SupportFlags & 0x02) != 0) Send(0x48, 0x00);
        _builtinMaskKnown = false;
    }

    public void Dispose()
    {
        try { _stream.Dispose(); } catch { }
    }
}
