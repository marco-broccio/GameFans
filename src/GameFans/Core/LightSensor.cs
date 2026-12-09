namespace GameFans.Core;

/// <param name="Lux">Light in the room, null without a sensor.</param>
public sealed record LightReading(bool Connected, double? Lux, string? Error);

/// <summary>
/// Reads a Yoctopuce USB light sensor (Yocto-Light), with the maker's library. Nothing is loaded
/// until the first reading, and the sensor can be plugged in or out at any time.
/// </summary>
public static class LightSensor
{
    private static readonly object Gate = new();
    private static bool _ready;

    public static LightReading Read()
    {
        lock (Gate)
        {
            try
            {
                var error = "";
                if (!_ready)
                {
                    // Fails when another program (e.g. VirtualHub) is already using the sensor.
                    if (YAPI.RegisterHub("usb", ref error) != YAPI.SUCCESS) return new(false, null, error);
                    _ready = true;
                }
                YAPI.UpdateDeviceList(ref error);   // notices a sensor plugged in since last time
                for (var s = YLightSensor.FirstLightSensor(); s != null; s = s.nextLightSensor())
                {
                    if (!s.isOnline()) continue;
                    var lux = s.get_currentValue();
                    if (lux != YLightSensor.CURRENTVALUE_INVALID) return new(true, lux, null);
                }
                return new(false, null, null);
            }
            catch (Exception ex)
            {
                return new(false, null, ex.Message);
            }
        }
    }

    public static void Close()
    {
        lock (Gate)
        {
            if (!_ready) return;
            _ready = false;
            try { YAPI.FreeAPI(); }
            catch (Exception ex) { Log.Write("Chiusura sensore di luce: " + ex.Message); }
        }
    }
}
