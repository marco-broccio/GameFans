using System.Text.Json;
using GameFans.Core;

namespace GameFans;

/// <summary>Automatic brightness, by time of day or by the light in the room.</summary>
public sealed partial class MainForm
{
    private readonly System.Windows.Forms.Timer _scheduleTimer = new() { Interval = 30 * 1000 };
    // What was last sent to each monitor. Sent again only when the schedule asks for something else,
    // so a change made by hand on the monitor stays until then. Only touched inside the brightness queue.
    private readonly Dictionary<string, int> _scheduled = new();
    private double? _lux;   // smoothed, so a passing shadow doesn't move the screens
    private const string SensorShopUrl = "https://sensorfactory.shop/en/environmental-sensors/188-yocto-light-v4.html";

    private void ScheduleTick()
    {
        var cfg = _store.Current.Brightness;
        var sensor = cfg.Enabled && cfg.UseSensor;
        // The room changes at any moment, the clock slowly.
        _scheduleTimer.Interval = sensor ? 5000 : 30000;
        // While locked the OLED protection owns the brightness.
        if (!cfg.Enabled || _oled.Locked || _shutdown) return;
        var now = DateTime.Now.TimeOfDay;
        var screens = cfg.Screens.ToList();
        QueueBrightness(() =>
        {
            double? night = null;
            if (sensor)
            {
                var reading = LightSensor.Read();
                Send("lightSensor", reading);
                _lux = reading.Lux is { } l ? (_lux is { } old ? old + (l - old) * 0.4 : l) : null;
                if (_lux is { } smooth) night = BrightnessSchedule.NightFromLux(cfg, smooth);
            }
            foreach (var (screen, levels) in screens)
            {
                var percent = BrightnessSchedule.Mix(levels, night ?? BrightnessSchedule.Night(cfg, now));
                if (_scheduled.TryGetValue(screen, out var last))
                {
                    if (last == percent) continue;
                    if (night != null)
                    {
                        // Ignore small variations, and move in small steps.
                        if (Math.Abs(percent - last) < 4) continue;
                        percent = last + Math.Clamp(percent - last, -5, 5);
                    }
                }
                if (!MonitorBrightness.SetPercent(screen, percent)) continue;   // retried at the next tick
                _scheduled[screen] = percent;
                Log.Write($"Luminosità automatica: {screen} al {percent}%");
            }
        });
    }

    /// <summary>Forget what was sent, so the next tick sends it again.</summary>
    private void ReapplySchedule()
    {
        QueueBrightness(_scheduled.Clear);
        ScheduleTick();
    }

    /// <summary>
    /// Reads the monitors for the Brightness page. A monitor seen for the first time starts with
    /// its current brightness by day and a bit more than half of it by night.
    /// </summary>
    private void LoadBrightness() => QueueBrightness(() =>
    {
        Send("lightSensor", LightSensor.Read());
        var current = MonitorBrightness.Read();
        Ui(() =>
        {
            var missing = current.Keys.Where(k => !_store.Current.Brightness.Screens.ContainsKey(k)).ToList();
            if (missing.Count > 0)
                Mutate(s =>
                {
                    foreach (var k in missing)
                        s.Brightness.Screens.TryAdd(k, new ScreenBrightness { Day = current[k], Night = (int)Math.Round(current[k] * 0.6) });
                });
            Send("brightness", Screen.AllScreens.Select((s, i) => new
            {
                id = s.DeviceName,
                name = $"Monitor {i + 1}" + (s.Primary ? " (principale)" : ""),
                size = $"{s.Bounds.Width} × {s.Bounds.Height}",
                current = current.TryGetValue(s.DeviceName, out var c) ? c : (int?)null,
            }).ToList());
        });
    });

    private void SetBrightness(JsonElement options)
    {
        Mutate(s =>
        {
            var b = s.Brightness;
            foreach (var prop in options.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "enabled": b.Enabled = prop.Value.GetBoolean(); break;
                    case "dayFrom": if (IsTime(prop.Value.GetString())) b.DayFrom = prop.Value.GetString()!; break;
                    case "nightFrom": if (IsTime(prop.Value.GetString())) b.NightFrom = prop.Value.GetString()!; break;
                    case "fadeMin": b.FadeMin = Math.Clamp(prop.Value.GetInt32(), 0, 180); break;
                    case "useSensor": b.UseSensor = prop.Value.GetBoolean(); break;
                    case "darkLux": b.DarkLux = Math.Clamp(prop.Value.GetInt32(), 0, 1000); break;
                    case "brightLux": b.BrightLux = Math.Clamp(prop.Value.GetInt32(), 10, 10000); break;
                    case "screen":
                        var id = prop.Value.GetProperty("id").GetString()!;
                        b.Screens[id] = new ScreenBrightness
                        {
                            Day = Math.Clamp(prop.Value.GetProperty("day").GetInt32(), 0, 100),
                            Night = Math.Clamp(prop.Value.GetProperty("night").GetInt32(), 0, 100),
                        };
                        break;
                }
            }
            b.BrightLux = Math.Max(b.BrightLux, b.DarkLux + 10);
            Ui(ReapplySchedule);
        });
    }

    private static bool IsTime(string? text) => TimeSpan.TryParseExact(text, @"hh\:mm", null, out _);
}
