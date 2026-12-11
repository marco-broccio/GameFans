using System.Diagnostics;
using HidSharp;
using HidSharp.Reports;
using HidSharp.Reports.Input;

namespace GameFans.Core;

/// <summary>What the wheel is doing right now.</summary>
/// <param name="Buttons">How many buttons the wheel declares.</param>
/// <param name="Pressed">Buttons down now, or tapped since the previous reading (encoder clicks are very short).</param>
/// <param name="Hat">D-pad direction, 0 = up and clockwise from there, null when centered.</param>
/// <param name="Axes">Analog inputs (paddles, sticks), 0-100.</param>
public sealed record WheelState(bool Connected, string? Name, int Buttons, int[] Pressed, int? Hat, int[] Axes, string? Error)
{
    public static readonly WheelState None = new(false, null, 0, [], null, [], null);
}

/// <summary>
/// Reads the inputs of a Gomez Sim Industries (GSI) wheel over USB HID.
/// Read only: it never writes to the wheel, so it can run next to SimHub.
/// </summary>
public sealed class GsiWheel : IDisposable
{
    private const int Vid = 0x35F9;
    private const byte InputReportId = 0x01;
    private const uint ButtonPage = 0x0009;
    private const uint HatUsage = 0x00010039;

    private CancellationTokenSource? _cts;

    /// <summary>Raised on the reading thread, at most about 30 times a second.</summary>
    public event Action<WheelState>? Changed;

    public void Start()
    {
        if (_cts != null) return;
        var cts = _cts = new CancellationTokenSource();
        new Thread(() => Run(cts.Token)) { IsBackground = true, Name = "GSI wheel" }.Start();
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    public void Dispose() => Stop();

    private void Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var state = WheelState.None;
            try
            {
                var device = DeviceList.Local.GetHidDevices(Vid).FirstOrDefault(d => d.GetMaxInputReportLength() > 0);
                if (device != null) Read(device, stop);
            }
            catch (Exception ex)
            {
                // Also what happens when the cable is pulled.
                Log.Write("Volante GSI: " + ex.Message);
                state = state with { Error = ex.Message };
            }
            if (stop.IsCancellationRequested) break;
            Changed?.Invoke(state);
            stop.WaitHandle.WaitOne(2000);
        }
    }

    private void Read(HidDevice device, CancellationToken stop)
    {
        var descriptor = device.GetReportDescriptor();
        var item = descriptor.DeviceItems.First(i => i.InputReports.Any(r => r.ReportID == InputReportId));
        var report = item.InputReports.First(r => r.ReportID == InputReportId);
        var parser = item.CreateDeviceItemInputParser();
        var name = device.GetProductName();
        var buttons = report.GetAllUsages().Where(u => u >> 16 == ButtonPage).Select(u => (int)(u & 0xFFFF)).DefaultIfEmpty(0).Max();

        if (!device.TryOpen(out var stream)) throw new IOException("Impossibile aprire il volante.");
        using (stream)
        {
            stream.ReadTimeout = 100;
            var buffer = new byte[device.GetMaxInputReportLength()];
            var down = new SortedSet<int>();
            var tapped = new SortedSet<int>();
            var axes = new SortedDictionary<uint, int>();
            int? hat = null;
            WheelState? sent = null;
            var clock = Stopwatch.StartNew();
            Send();

            while (!stop.IsCancellationRequested)
            {
                var length = 0;
                try { length = stream.Read(buffer, 0, buffer.Length); }
                catch (TimeoutException) { }   // nothing moved

                if (length > 0 && buffer[0] == InputReportId && parser.TryParseReport(buffer, 0, report))
                {
                    for (var i = 0; i < parser.ValueCount; i++)
                    {
                        var value = parser.GetValue(i);
                        var usage = value.Usages.FirstOrDefault();
                        if (usage >> 16 == ButtonPage)
                        {
                            var number = (int)(usage & 0xFFFF);
                            if (value.GetLogicalValue() != 0) { down.Add(number); tapped.Add(number); }
                            else down.Remove(number);
                        }
                        else if (usage == HatUsage)
                        {
                            var raw = value.GetLogicalValue() - value.DataItem.LogicalMinimum;
                            hat = raw >= 0 && raw < 8 && value.GetLogicalValue() <= value.DataItem.LogicalMaximum ? raw : null;
                        }
                        else if (usage != 0)
                        {
                            var min = value.DataItem.LogicalMinimum;
                            var range = value.DataItem.LogicalMaximum - min;
                            if (range > 0) axes[usage] = Math.Clamp((int)Math.Round((value.GetLogicalValue() - min) * 100.0 / range), 0, 100);
                        }
                    }
                }

                if (clock.ElapsedMilliseconds >= 33) Send();
            }

            void Send()
            {
                clock.Restart();
                var state = new WheelState(true, name, buttons, down.Union(tapped).Order().ToArray(), hat, axes.Values.ToArray(), null);
                tapped.Clear();
                if (sent != null && sent.Hat == state.Hat && sent.Pressed.SequenceEqual(state.Pressed) && sent.Axes.SequenceEqual(state.Axes)) return;
                sent = state;
                Changed?.Invoke(state);
            }
        }
    }
}
