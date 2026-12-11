using System.Text.Json;
using System.Text.RegularExpressions;
using GameFans.Core;

namespace GameFans;

/// <summary>The Devices page: the sim racing wheel and its LEDs.</summary>
public sealed partial class MainForm
{
    private readonly GsiWheel _wheel = new();
    private readonly WheelLights _wheelLights = new();
    private volatile bool _devicesPage;
    private bool _lightsEnabled;

    private void InitWheel()
    {
        _wheel.Changed += state =>
        {
            _wheelLights.Input(state.Pressed);
            if (_devicesPage) Ui(() =>
            {
                if (_webReady && Visible && WindowState != FormWindowState.Minimized) Send("wheel", state);
            });
        };
        _wheelLights.StatusChanged += status => Send("wheelLights", new { status });
        ApplyWheel(_store.Current.Wheel);
    }

    private void ApplyWheel(WheelSettings s)
    {
        _lightsEnabled = s.Enabled;
        _wheelLights.Apply(s.Enabled, s.Colors.ToArray(), s.PressColor, s.Brightness);
        UpdateWheelReader();
    }

    /// <summary>The wheel is read for the button blink, and to show it on its page.</summary>
    private void UpdateWheelReader()
    {
        if (_devicesPage || _lightsEnabled) _wheel.Start();
        else _wheel.Stop();
    }

    private void SetDevicesPage(bool open)
    {
        _devicesPage = open;
        // Start over, so the page gets the current state even if nothing moves.
        if (open) _wheel.Stop();
        UpdateWheelReader();
        if (open) Send("wheelLights", new { status = _wheelLights.Status });
    }

    private void SetWheel(JsonElement options)
    {
        static bool IsColor(string? c) => c != null && Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$");
        Mutate(s =>
        {
            var w = s.Wheel;
            foreach (var prop in options.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "enabled": w.Enabled = prop.Value.GetBoolean(); break;
                    case "brightness": w.Brightness = Math.Clamp(prop.Value.GetInt32(), 0, 100); break;
                    case "pressColor": if (IsColor(prop.Value.GetString())) w.PressColor = prop.Value.GetString()!; break;
                    case "colors":
                        var colors = prop.Value.EnumerateArray().Select(c => c.GetString()).ToList();
                        if (colors.Count == WheelLights.ButtonCount && colors.All(IsColor)) w.Colors = colors!;
                        break;
                    case "reset": s.Wheel = w = new WheelSettings { Enabled = w.Enabled }; break;
                }
            }
            Ui(() => ApplyWheel(s.Wheel));
        });
    }
}
