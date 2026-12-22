using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using GameFans.Core;
using Microsoft.Win32;

namespace GameFans;

/// <summary>OLED protection: follows what <see cref="OledGuard"/> decides.</summary>
public sealed partial class MainForm
{
    private readonly OledGuard _oled = new();
    private readonly Dictionary<string, OledCoverForm> _covers = new();
    private readonly System.Windows.Forms.Timer _oledTimer = new() { Interval = 1000 };

    private void OledTick()
    {
        var cfg = _store.Current.Oled;
        var before = _oled.Stage;
        var linked = LinkedGameInForeground();
        // Games ask to keep the screen on too: for a linked game that must not count as a video.
        var video = !linked && OledGuard.DisplayRequired();
        var playing = cfg.NeverInGame && GameRunning();
        var stage = _oled.Update(cfg, linked || AutoGameDetected, video || playing);

        // Before removing the covers, or the desktop would show for a moment.
        var filtered = ScreenBlackout.Set(_oled.Locked && stage == OledStage.Off && ProtectedScreens(cfg).Any());
        if (stage == OledStage.Active || _oled.Locked) RemoveCovers();
        else if (OledGuard.ExclusiveFullscreen()) RemoveCovers();   // only the standby stage applies
        else UpdateCovers(cfg, stage);
        ScreenBlackout.HidePointer(ScreenBlackout.Active || stage >= OledStage.Black && _covers.Count > 0);

        if (stage != before)
        {
            Log.Write($"Protezione OLED: {before} → {stage}");
            if (stage == OledStage.Off && ProtectedScreens(cfg).Any())
            {
                // No standby on the lock screen: devices that report all the time undo it at once, and the screen
                // flashes. The black filter is enough; if Windows refuses it, at least the brightness goes down.
                if (!_oled.Locked) SetMonitorsOff();
                else if (!filtered)
                {
                    Log.Write("Protezione OLED: filtro nero non disponibile, abbasso la luminosità");
                    var names = ProtectedScreens(cfg).Select(s => s.DeviceName).ToList();
                    QueueBrightness(() => MonitorBrightness.Dim(names));
                }
            }
            if (_oled.WokenByController && before == OledStage.Off) WakeMonitors();
            // Come back quickly when covered, otherwise once a second is plenty.
            _oledTimer.Interval = stage == OledStage.Active ? 1000 : 200;
            OverlayTick();
        }
    }

    /// <summary>A linked game is open (even in the background), or something that looks like a game is fullscreen.</summary>
    private bool GameRunning() =>
        _lastState?.RunningGames.Count > 0 || AutoGameDetected || OledGuard.ExclusiveFullscreen();

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        Ui(() =>
        {
            _oled.SetLocked(e.Reason == SessionSwitchReason.SessionLock);
            if (!_oled.Locked)
            {
                QueueBrightness(MonitorBrightness.Restore);
                ReapplySchedule();   // the time may have changed while locked
            }
            OledTick();
        });
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        Ui(() =>
        {
            _oled.NoteResume();
            OledTick();
        });
    }

    // One at a time and in order, away from the UI thread (DDC/CI is slow).
    private Task _brightness = Task.CompletedTask;

    private void QueueBrightness(Action action) => _brightness = _brightness.ContinueWith(_ =>
    {
        try { action(); }
        catch (Exception ex) { Log.Write("Luminosità monitor: " + ex.Message); }
    }, TaskScheduler.Default);

    /// <summary>On exit: nobody else would put the brightness back.</summary>
    private void RestoreBrightnessNow()
    {
        QueueBrightness(MonitorBrightness.Restore);
        _brightness.Wait(TimeSpan.FromSeconds(8));
    }

    private bool LinkedGameInForeground()
    {
        try
        {
            var pid = FpsMonitor.ForegroundPid();
            if (pid == 0 || _lastActive?.Reason != "game") return false;
            using var p = Process.GetProcessById(pid);
            var exe = p.ProcessName + ".exe";
            return _store.Current.Games.ToList().Any(g => g.Enabled && string.Equals(g.Exe, exe, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static IEnumerable<Screen> ProtectedScreens(OledSettings cfg) =>
        Screen.AllScreens.Where(s => !cfg.ExcludedScreens.Contains(s.DeviceName));

    private void UpdateCovers(OledSettings cfg, OledStage stage)
    {
        var screens = ProtectedScreens(cfg).ToDictionary(s => s.DeviceName, s => s.Bounds);
        foreach (var name in _covers.Keys.Where(n => !screens.ContainsKey(n)).ToList())
        {
            _covers[name].Dispose();
            _covers.Remove(name);
        }
        var percent = stage == OledStage.Dim ? cfg.DimPercent : 100;
        foreach (var (name, bounds) in screens)
        {
            if (!_covers.TryGetValue(name, out var cover)) _covers[name] = cover = new OledCoverForm();
            cover.Cover(bounds, percent);
        }
    }

    private void RemoveCovers()
    {
        foreach (var c in _covers.Values) c.Dispose();
        _covers.Clear();
    }

    /// <summary>Standby for every monitor (Windows can't do just one): OLED panels run their pixel care then.</summary>
    private void SetMonitorsOff() => PostMessage(Handle, 0x0112, 0xF170, 2);   // WM_SYSCOMMAND, SC_MONITORPOWER

    private static void WakeMonitors() => mouse_event(0x0001, 0, 0, 0, IntPtr.Zero);   // an empty mouse move

    private void SendScreens() => Send("screens", Screen.AllScreens.Select((s, i) => new
    {
        id = s.DeviceName,
        name = $"Monitor {i + 1}" + (s.Primary ? " (principale)" : ""),
        size = $"{s.Bounds.Width} × {s.Bounds.Height}",
    }));

    private void SetOled(JsonElement options)
    {
        Mutate(s =>
        {
            var o = s.Oled;
            foreach (var prop in options.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "enabled": o.Enabled = prop.Value.GetBoolean(); break;
                    case "neverInGame": o.NeverInGame = prop.Value.GetBoolean(); break;
                    case "dimAfterMin": o.DimAfterMin = Math.Clamp(prop.Value.GetInt32(), 1, 60); break;
                    case "blackAfterMin": o.BlackAfterMin = Math.Clamp(prop.Value.GetInt32(), 1, 120); break;
                    case "offAfterMin": o.OffAfterMin = Math.Clamp(prop.Value.GetInt32(), 0, 240); break;
                    case "inGameAfterMin": o.InGameAfterMin = Math.Clamp(prop.Value.GetInt32(), 1, 120); break;
                    case "dimPercent": o.DimPercent = Math.Clamp(prop.Value.GetInt32(), 20, 90); break;
                    case "excludedScreens":
                        o.ExcludedScreens = prop.Value.EnumerateArray().Select(x => x.GetString()!).ToList();
                        break;
                }
            }
            // Each stage can't start before the previous one.
            o.BlackAfterMin = Math.Max(o.BlackAfterMin, o.DimAfterMin);
            if (o.OffAfterMin > 0) o.OffAfterMin = Math.Max(o.OffAfterMin, o.BlackAfterMin);
        });
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
}
