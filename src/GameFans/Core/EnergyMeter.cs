using System.Text.Json;

namespace GameFans.Core;

/// <summary>
/// Energy drawn from the wall since the PC was switched on, plus a partial counter the user can reset.
/// Saved to disk so that restarting the app (e.g. after an update) doesn't lose the count.
/// Used only from the engine thread.
/// </summary>
public sealed class EnergyMeter
{
    private sealed record Saved(DateTime BootUtc, double SessionWh, double SessionSec, double TripWh, double TripSec);

    private static readonly string FilePath = System.IO.Path.Combine(SettingsStore.Dir, "energy.json");
    private readonly DateTime _boot = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
    private DateTime _last = DateTime.UtcNow;
    private DateTime _savedAt = DateTime.UtcNow;
    private bool _ended;

    public double SessionWh { get; private set; }
    public double SessionSec { get; private set; }
    public double TripWh { get; private set; }
    public double TripSec { get; private set; }

    public EnergyMeter()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath));
            // Another boot time means the PC was off in between. The margin covers clock adjustments.
            if (s == null || Math.Abs((s.BootUtc - _boot).TotalMinutes) > 2) return;
            (SessionWh, SessionSec, TripWh, TripSec) = (s.SessionWh, s.SessionSec, s.TripWh, s.TripSec);
        }
        catch (Exception ex) { Log.Write("Contatore energia non leggibile: " + ex.Message); }
    }

    public void Add(double watts)
    {
        var now = DateTime.UtcNow;
        var sec = (now - _last).TotalSeconds;
        _last = now;
        // A long gap is standby or a frozen system: nothing was measured there.
        if (sec <= 0 || sec > 36) return;
        var wh = watts * sec / 3600;
        SessionWh += wh; SessionSec += sec;
        TripWh += wh; TripSec += sec;
        if ((now - _savedAt).TotalSeconds >= 60) Save();
    }

    public void ResetTrip()
    {
        TripWh = TripSec = 0;
        Save();
    }

    /// <summary>With Windows fast startup the boot time survives a shutdown, so the file has to go.</summary>
    public void EndSession()
    {
        _ended = true;
        try { File.Delete(FilePath); }
        catch (Exception ex) { Log.Write("Contatore energia non azzerato: " + ex.Message); }
    }

    public void Save()
    {
        if (_ended) return;
        _savedAt = DateTime.UtcNow;
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Saved(_boot, SessionWh, SessionSec, TripWh, TripSec)));
        }
        catch (Exception ex) { Log.Write("Contatore energia non salvato: " + ex.Message); }
    }
}
