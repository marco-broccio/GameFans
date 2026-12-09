namespace GameFans.Core;

/// <summary>Day and night brightness, with a gradual change between the two.</summary>
public static class BrightnessSchedule
{
    /// <summary>How much "night" it is: 0 = day values, 1 = night values, in between while fading.</summary>
    public static double Night(BrightnessSettings cfg, TimeSpan now)
    {
        var day = Parse(cfg.DayFrom, new TimeSpan(8, 0, 0));
        var night = Parse(cfg.NightFrom, new TimeSpan(20, 0, 0));
        if (day == night) return 0;
        // Whichever started most recently is the current period, also across midnight.
        var sinceDay = Since(now, day);
        var sinceNight = Since(now, night);
        var fade = Math.Max(0, cfg.FadeMin);
        double Progress(double minutes) => fade == 0 ? 1 : Math.Min(1, minutes / fade);
        return sinceDay < sinceNight ? 1 - Progress(sinceDay) : Progress(sinceNight);
    }

    /// <summary>
    /// The same measure from the light in the room. Logarithmic, like the eye:
    /// going from 20 to 40 lux matters as much as going from 150 to 300.
    /// </summary>
    public static double NightFromLux(BrightnessSettings cfg, double lux)
    {
        var dark = Math.Log(Math.Max(0, cfg.DarkLux) + 1);
        var bright = Math.Log(Math.Max(cfg.DarkLux + 1, cfg.BrightLux) + 1);
        return 1 - Math.Clamp((Math.Log(Math.Max(0, lux) + 1) - dark) / (bright - dark), 0, 1);
    }

    /// <summary>Brightness in percent for a monitor at this time of day.</summary>
    public static int Level(BrightnessSettings cfg, ScreenBrightness levels, TimeSpan now) =>
        Mix(levels, Night(cfg, now));

    public static int Mix(ScreenBrightness levels, double night) =>
        (int)Math.Round(levels.Day + (levels.Night - levels.Day) * night);

    private static double Since(TimeSpan now, TimeSpan start) => ((now - start).TotalMinutes + 1440) % 1440;

    private static TimeSpan Parse(string text, TimeSpan fallback) =>
        TimeSpan.TryParseExact(text, @"hh\:mm", null, out var t) ? t : fallback;
}
