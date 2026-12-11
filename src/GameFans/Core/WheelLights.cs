using System.Diagnostics;
using System.Drawing;
using HidSharp;

namespace GameFans.Core;

/// <summary>
/// Drives the LEDs of the GSI X-29: 10 buttons with 2 LEDs each, with a double blink when one is pressed.
/// The packet was observed on the USB bus: report 0x04, then 01 00 14 and 20 RGB colors.
/// It is repeated every few seconds, and all LEDs are turned off when GameFans stops.
/// While SimHub is running GameFans leaves the LEDs to it.
/// </summary>
public sealed class WheelLights : IDisposable
{
    private const int Vid = 0x35F9;
    private const int Pid = 0x1006;   // X-29: other wheels may speak differently
    public const int ButtonCount = 10;
    private const int PacketLength = 64;
    private const int RepeatMs = 5000;

    private sealed record Config(bool Enabled, string[] Colors, string PressColor, int Brightness);

    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly long[] _pressedAt = Enumerable.Repeat(long.MinValue / 2, ButtonCount).ToArray();
    private HashSet<int> _down = [];
    private Config _config = new(false, [], "#000000", 0);
    private Thread? _thread;
    private volatile bool _stop;
    private HidStream? _stream;
    private byte[]? _last;

    /// <summary>"off", "on", "simhub", "nowheel" or "error".</summary>
    public string Status { get; private set; } = "off";
    public event Action<string>? StatusChanged;

    public void Apply(bool enabled, string[] colors, string pressColor, int brightness)
    {
        lock (_gate) _config = new Config(enabled && colors.Length == ButtonCount, colors, pressColor, Math.Clamp(brightness, 0, 100));
        if (_thread == null && enabled)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "GSI LEDs" };
            _thread.Start();
        }
        _wake.Set();
    }

    /// <summary>The buttons that are down on the wheel, numbered from 1.</summary>
    public void Input(IReadOnlyCollection<int> pressed)
    {
        lock (_gate)
        {
            foreach (var n in pressed)
                if (n >= 1 && n <= ButtonCount && !_down.Contains(n)) _pressedAt[n - 1] = Environment.TickCount64;
            _down = [.. pressed];
        }
        _wake.Set();
    }

    /// <summary>The packet that shows these colors. <paramref name="lit"/> marks the buttons showing the press color.</summary>
    public static byte[] Frame(string[] colors, string pressColor, double brightness, bool[] lit)
    {
        var packet = new byte[PacketLength];
        packet[0] = 0x04;
        packet[1] = 0x01;
        packet[2] = 0x00;
        packet[3] = ButtonCount * 2;
        for (var led = 0; led < ButtonCount * 2; led++)
        {
            var button = led / 2;
            var c = ColorTranslator.FromHtml(lit[button] ? pressColor : colors[button]);
            packet[4 + led * 3] = (byte)(c.R * brightness / 100);
            packet[5 + led * 3] = (byte)(c.G * brightness / 100);
            packet[6 + led * 3] = (byte)(c.B * brightness / 100);
        }
        return packet;
    }

    private void Run()
    {
        long nextProcessCheck = 0, retryAt = 0, sentAt = 0;
        var simHub = false;
        while (!_stop)
        {
            _wake.WaitOne(30);
            if (_stop) break;
            var now = Environment.TickCount64;
            Config config;
            var lit = new bool[ButtonCount];
            lock (_gate)
            {
                config = _config;
                // On for 100 ms, off for 100, on for 100.
                for (var i = 0; i < ButtonCount; i++) lit[i] = now - _pressedAt[i] is < 100 or >= 200 and < 300;
            }

            if (!config.Enabled) { Release(turnOff: true); Report("off"); _wake.WaitOne(500); continue; }
            if (now >= nextProcessCheck)
            {
                var found = Process.GetProcessesByName("SimHubWPF");
                simHub = found.Length > 0;
                foreach (var p in found) p.Dispose();
                nextProcessCheck = now + 3000;
            }
            if (simHub) { Release(turnOff: false); Report("simhub"); continue; }
            if (_stream == null && now < retryAt) continue;

            try
            {
                if (_stream == null)
                {
                    var device = DeviceList.Local.GetHidDevices(Vid, Pid).FirstOrDefault(d => d.GetMaxOutputReportLength() == PacketLength);
                    if (device == null) { retryAt = now + 2000; Report("nowheel"); continue; }
                    _stream = device.Open();
                    _stream.WriteTimeout = 500;
                }
                var frame = Frame(config.Colors, config.PressColor, config.Brightness, lit);
                if (_last == null || now - sentAt >= RepeatMs || !frame.AsSpan().SequenceEqual(_last))
                {
                    _stream.Write(frame);
                    _last = frame;
                    sentAt = now;
                }
                Report("on");
            }
            catch (Exception ex)
            {
                // Also what happens when the cable is pulled.
                if (Status != "error") Log.Write("LED del volante: " + ex.Message);
                Release(turnOff: false);
                retryAt = now + 2000;
                Report("error");
            }
        }
        Release(turnOff: true);
    }

    private void Release(bool turnOff)
    {
        if (_stream == null) return;
        try
        {
            if (turnOff)
            {
                var black = Frame(Enumerable.Repeat("#000000", ButtonCount).ToArray(), "#000000", 0, new bool[ButtonCount]);
                _stream.Write(black);
            }
        }
        catch (Exception ex) { Log.Write("LED del volante, spegnimento: " + ex.Message); }
        _stream.Dispose();
        _stream = null;
        _last = null;
    }

    private void Report(string status)
    {
        if (Status == status) return;
        Status = status;
        StatusChanged?.Invoke(status);
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread?.Join(1500);
    }
}
