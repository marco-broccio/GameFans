using System.Runtime.InteropServices;

namespace GameFans.Core;

public enum OledStage { Active, Dim, Black, Off }

/// <summary>
/// Decides how much to protect OLED screens, based on how long the user has been away.
/// It only decides: dimming, covering and turning off the monitors is done by the window.
/// </summary>
public sealed class OledGuard
{
    // After "black screen now" the mouse being let go doesn't count.
    private static readonly TimeSpan ForceGrace = TimeSpan.FromSeconds(2);
    // On the lock screen: how long the picture comes back to type the password.
    private static readonly TimeSpan RevealTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ResumeRevealTime = TimeSpan.FromSeconds(60);
    // Input after this much silence is a person; without silence it's a device that reports all the time.
    private static readonly TimeSpan InputSilence = TimeSpan.FromSeconds(3);

    private readonly ControllerWatcher _controllers = new();
    private DateTime? _forcedAt;
    private DateTime _inputAt = DateTime.UtcNow;
    private DateTime _controllerAt = DateTime.UtcNow;
    private DateTime _busyAt = DateTime.UtcNow;
    private DateTime? _lockedAt;
    private DateTime _revealUntil;
    private uint _lastInputTick;
    private DateTime _lastInputTickAt;

    public OledStage Stage { get; private set; }
    /// <summary>True when the last return was caused by a game controller, which doesn't wake a monitor by itself.</summary>
    public bool WokenByController { get; private set; }

    /// <summary>Goes to the black screen right away.</summary>
    public void ForceBlack() => _forcedAt = DateTime.UtcNow;

    /// <summary>
    /// Windows was locked (Win+L) or unlocked. While locked the stage goes to <see cref="OledStage.Off"/>
    /// at once, except for a while after someone uses the mouse or keyboard, or the PC wakes from sleep.
    /// </summary>
    public void SetLocked(bool locked)
    {
        _lockedAt = locked ? DateTime.UtcNow : null;
        _forcedAt = null;
        _busyAt = DateTime.UtcNow;
        _lastInputTick = LastInputTick();
        _lastInputTickAt = DateTime.UtcNow;
        if (!locked) _revealUntil = default;
    }

    /// <summary>The PC woke from sleep: whoever did it needs to see the lock screen.</summary>
    public void NoteResume() => _revealUntil = DateTime.UtcNow + ResumeRevealTime;

    public bool Locked => _lockedAt != null;

    /// <param name="inGame">A game is in the foreground: wait longer.</param>
    /// <param name="busy">A video is playing, or a game while "never in game" is on: leave the screen alone.</param>
    public OledStage Update(OledSettings cfg, bool inGame, bool busy)
    {
        var now = DateTime.UtcNow;
        var controller = _controllers.Poll();
        if (controller) _controllerAt = now;
        var inputIdle = Min(now - _inputAt, now - _controllerAt);

        // Locking means leaving: it wins over videos, games and controllers. Only the time since the lock counts:
        // a wheel or pad that keeps reporting (a game running) must not keep the screen on.
        if (_lockedAt is { } locked && cfg.Enabled)
        {
            // Letting go of Win+L is input too.
            if (LockScreenInput(now) && now - locked > ForceGrace) _revealUntil = now + RevealTime;
            return Set(now < _revealUntil ? OledStage.Active : OledStage.Off, false);
        }

        if (_forcedAt is { } at)
        {
            var since = now - at;
            if (since > ForceGrace && inputIdle < since - ForceGrace) _forcedAt = null;
            else return Set(Max(Decide(cfg, Thresholds(cfg, false).black + since, false), OledStage.Black), controller);
        }

        // When a video or game ends the countdown starts from there, not from the last key pressed before it.
        if (busy) _busyAt = now;
        var idle = Min(inputIdle, now - _busyAt);
        return Set(cfg.Enabled ? Decide(cfg, idle, inGame) : OledStage.Active, controller);
    }

    /// <summary>
    /// The lock screen's keyboard and mouse don't reach our window, only the time of the last input does.
    /// With a wheel that reports all the time that is useless, and the screen stays black until the unlock.
    /// </summary>
    private bool LockScreenInput(DateTime now)
    {
        var tick = LastInputTick();
        if (tick == _lastInputTick) return false;
        var silence = now - _lastInputTickAt;
        _lastInputTick = tick;
        _lastInputTickAt = now;
        return silence >= InputSilence;
    }

    private OledStage Set(OledStage stage, bool controller)
    {
        WokenByController = stage == OledStage.Active && Stage != OledStage.Active && controller;
        return Stage = stage;
    }

    public static OledStage Decide(OledSettings cfg, TimeSpan idle, bool inGame)
    {
        var (dim, black, off) = Thresholds(cfg, inGame);
        if (off is { } o && idle >= o) return OledStage.Off;
        if (idle >= black) return OledStage.Black;
        return idle >= dim ? OledStage.Dim : OledStage.Active;
    }

    /// <summary>Delays after which each stage starts. In game they are all shifted by the same amount.</summary>
    private static (TimeSpan dim, TimeSpan black, TimeSpan? off) Thresholds(OledSettings cfg, bool inGame)
    {
        var dim = Math.Max(1, cfg.DimAfterMin);
        var black = Math.Max(dim, cfg.BlackAfterMin);
        var extra = inGame ? Math.Max(0, cfg.InGameAfterMin - dim) : 0;
        TimeSpan? off = cfg.OffAfterMin > 0 ? TimeSpan.FromMinutes(Math.Max(black, cfg.OffAfterMin) + extra) : null;
        return (TimeSpan.FromMinutes(dim + extra), TimeSpan.FromMinutes(black + extra), off);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    private static OledStage Max(OledStage a, OledStage b) => a > b ? a : b;

    // ---------- Windows ----------

    /// <summary>
    /// Asks Windows to send <paramref name="window"/> a WM_INPUT message for every mouse and keyboard event,
    /// also in the background: the window then calls <see cref="NoteInput"/>. What was pressed is never read.
    /// GetLastInputInfo can't be used: wheels and pedals that report all the time keep it at zero forever.
    /// </summary>
    public static bool ListenForInput(IntPtr window)
    {
        const uint RIDEV_INPUTSINK = 0x100;
        var devices = new ushort[] { 2, 6 }   // mouse, keyboard
            .Select(usage => new RAWINPUTDEVICE { UsagePage = 1, Usage = usage, Flags = RIDEV_INPUTSINK, Target = window })
            .ToArray();
        return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    /// <summary>The mouse or the keyboard was just used.</summary>
    public void NoteInput() => _inputAt = DateTime.UtcNow;

    private static uint LastInputTick()
    {
        var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.Time : 0;
    }

    /// <summary>True while a player or browser asks Windows to keep the display on (video, presentation).</summary>
    public static bool DisplayRequired()
    {
        const int SystemExecutionState = 16;
        const uint ES_DISPLAY_REQUIRED = 0x2;
        return CallNtPowerInformation(SystemExecutionState, IntPtr.Zero, 0, out var state, sizeof(uint)) == 0
               && (state & ES_DISPLAY_REQUIRED) != 0;
    }

    /// <summary>Games running in exclusive fullscreen would be minimized by a window drawn over them.</summary>
    public static bool ExclusiveFullscreen()
    {
        const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
        return SHQueryUserNotificationState(out var state) == 0 && state == QUNS_RUNNING_D3D_FULL_SCREEN;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("powrprof.dll")] private static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out uint output, int outputSize);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}

/// <summary>
/// Notices activity on game controllers, wheels and pedals, which Windows doesn't count as user input.
/// Uses the joystick API because it covers every kind of device, not just Xbox pads.
/// </summary>
public sealed class ControllerWatcher
{
    private const int MaxDevices = 16;
    // About 3% of an axis range: more than the noise of a resting stick.
    private const int AxisNoise = 2000;
    private readonly Dictionary<uint, JOYINFOEX> _last = new();
    private DateTime _scannedAt;

    /// <summary>True if a button or axis changed, or a button is held, since the previous call.</summary>
    public bool Poll()
    {
        var active = false;
        // Asking for absent devices is slow: look for new ones only every few seconds.
        var scan = (DateTime.UtcNow - _scannedAt).TotalSeconds >= 10;
        if (scan) _scannedAt = DateTime.UtcNow;
        for (uint id = 0; id < MaxDevices; id++)
        {
            var known = _last.TryGetValue(id, out var old);
            if (!known && !scan) continue;
            var now = new JOYINFOEX { Size = (uint)Marshal.SizeOf<JOYINFOEX>(), Flags = 0xFF };   // JOY_RETURNALL
            if (joyGetPosEx(id, ref now) != 0) { _last.Remove(id); continue; }
            if (!known) { _last[id] = now; continue; }
            if (now.Buttons != 0 || now.Buttons != old.Buttons || now.Pov != old.Pov
                || Moved(now.X, old.X) || Moved(now.Y, old.Y) || Moved(now.Z, old.Z)
                || Moved(now.R, old.R) || Moved(now.U, old.U) || Moved(now.V, old.V))
            {
                active = true;
                // The baseline only moves on activity, so a slow steady movement still adds up.
                _last[id] = now;
            }
        }
        return active;
    }

    private static bool Moved(uint a, uint b) => Math.Abs((long)a - b) > AxisNoise;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOYINFOEX
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }

    [DllImport("winmm.dll")] private static extern int joyGetPosEx(uint id, ref JOYINFOEX info);
}
