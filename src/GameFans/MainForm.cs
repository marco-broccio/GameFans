using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using GameFans.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GameFans;

public sealed partial class MainForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(10, 12, 20) };
    private readonly NotifyIcon _tray = new();
    private readonly ContextMenuStrip _trayMenu = new();
    private readonly SettingsStore _store;
    private readonly FanEngine _engine;
    private readonly Updater _updater = new();
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 2 * 60 * 60 * 1000 };
    private readonly System.Windows.Forms.Timer _autoApplyTimer = new() { Interval = 30 * 1000 };
    private bool _webReady;
    private bool _exiting;
    private readonly bool _startHidden;
    private volatile ActiveInfo? _lastActive;
    private volatile EngineState? _lastState;
    private readonly FpsMonitor _fps = new();
    private readonly StutterAnalyzer _stutters = new();
    private readonly RgbService _rgb;
    private OverlayForm? _overlay;
    private readonly System.Windows.Forms.Timer _overlayTimer = new() { Interval = 500 };
    private const int HotkeyOverlay = 0x4746;

    public MainForm(bool startHidden, bool justUpdated = false)
    {
        _startHidden = startHidden;
        Text = "GameFans";
        Icon = LoadIcon();
        FitToScale(DeviceDpi, Screen.PrimaryScreen!.WorkingArea, resize: true);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(10, 12, 20);
        Controls.Add(_web);

        _store = new SettingsStore();
        var writeError = SettingsStore.CheckWritable();
        Log.Write($"Avvio GameFans {_updater.CurrentVersion} (admin={Elevation.IsAdmin()}, exe={Environment.ProcessPath})");
        if (writeError != null) Log.Write("Cartella dati non scrivibile: " + writeError);
        _store.Load();
        _engine = new FanEngine(_store);
        _rgb = new RgbService(BoardName());
        _rgb.StatusChanged += st =>
        {
            Send("rgb", st);
            // Make sure every detected zone has saved settings the UI can edit.
            if (st.Available && st.Zones.Any(z => _store.Current.Rgb.Zones.All(s => s.Id != z.Id)))
                Mutate(s =>
                {
                    foreach (var z in st.Zones.Where(z => s.Rgb.Zones.All(x => x.Id != z.Id)))
                        s.Rgb.Zones.Add(new RgbZoneSettings { Id = z.Id, LedCount = z.Addressable ? 30 : 1 });
                });
        };
        _rgb.Apply(CloneRgb(_store.Current.Rgb));
        _engine.ProfileOverride = () => _stress.ProfileOverride;
        _engine.LowImpact = () => LiteMode;
        _engine.StateUpdated += s =>
        {
            _rgb.SetContext(s.CpuTemp, s.GpuTemp, s.Active.Color);
            _lastState = s;
            var wasRunning = _stress.Running;
            _stress.Check(s, _store.Current.FailsafeCpu, _store.Current.FailsafeGpu);
            if (wasRunning && _webReady && Visible && WindowState != FormWindowState.Minimized) Send("stress", _stress.Status);
            if (_webReady && Visible && WindowState != FormWindowState.Minimized) Send("state", s);
        };
        _engine.ActiveChanged += OnActiveChanged;
        _updater.Changed += s => Ui(() =>
        {
            Send("update", s);
            if (s.State == "ready") TryAutoApply();
        });
        _updater.BlockedVersion = _store.Current.UpdateBlockedVersion;
        _updater.Blocked += v =>
        {
            if (_shutdown) { _store.Current.UpdateBlockedVersion = v; _store.Save(); }
            else Mutate(s => s.UpdateBlockedVersion = v);
        };

        SetupTray();
        _engine.Start();

        _updateTimer.Tick += async (_, _) => { if (_store.Current.AutoUpdate) await _updater.CheckAndDownloadAsync(); };
        _updateTimer.Start();

        var firstCheck = new System.Windows.Forms.Timer { Interval = 8000 };
        firstCheck.Tick += async (_, _) =>
        {
            firstCheck.Stop();
            firstCheck.Dispose();
            if (_store.Current.AutoUpdate) await _updater.CheckAndDownloadAsync();
        };
        firstCheck.Start();

        _autoApplyTimer.Tick += (_, _) => TryAutoApply();
        _autoApplyTimer.Start();

        _stutters.Detected += e => Send("stutter", e);
        _overlayTimer.Tick += (_, _) => OverlayTick();
        _graphTimer.Tick += (_, _) => GraphTick();
        _overlayTimer.Start();
        _oledTimer.Tick += (_, _) => OledTick();
        _oledTimer.Start();
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        QueueBrightness(MonitorBrightness.Restore);   // left low if the app was closed while locked
        _scheduleTimer.Tick += (_, _) => ScheduleTick();
        _scheduleTimer.Start();
        ScheduleTick();

        if (justUpdated && _store.Current.Notifications)
        {
            var hello = new System.Windows.Forms.Timer { Interval = 3000 };
            hello.Tick += (_, _) =>
            {
                hello.Stop();
                hello.Dispose();
                _tray.ShowBalloonTip(4000, "GameFans aggiornato", $"Ora stai usando la versione {_updater.CurrentVersion}.", ToolTipIcon.Info);
            };
            hello.Start();
        }
    }

    /// <summary>
    /// The window size is in physical pixels, the page inside grows with the Windows scale:
    /// at 150% the window must be 1.5 times bigger to show the same things. Never larger than the screen.
    /// </summary>
    private void FitToScale(int dpi, Rectangle area, bool resize)
    {
        Size Scaled(int w, int h) => new(Math.Min(w * dpi / 96, area.Width), Math.Min(h * dpi / 96, area.Height));
        MinimumSize = Scaled(1080, 700);
        if (resize) Size = Scaled(1360, 860);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // Before the base class: it applies the size Windows suggests, which must not be blocked by the old minimum.
        FitToScale(e.DeviceDpiNew, Screen.FromRectangle(e.SuggestedRectangle).WorkingArea, resize: false);
        base.OnDpiChanged(e);
    }

    // ---------- stutter fixes ----------

    /// <summary>Runs an action suggested by the stutter log. Returns a message for the user.</summary>
    private async Task<object> RunStutterFix(string code, string? game)
    {
        if (code.StartsWith("uri:"))
        {
            var uri = code[4..];
            // Only Windows settings pages, nothing else.
            if (!uri.StartsWith("ms-settings:") && !uri.StartsWith("windowsdefender:"))
                return new { ok = false, message = "Azione non consentita." };
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return new { ok = true, message = "Impostazioni aperte." };
        }

        if (code is "fans:gpu" or "fans:cpu")
        {
            var group = code[5..];
            return await _engine.Invoke<object>(() =>
            {
                var s = _store.Current;
                var binding = s.Games.FirstOrDefault(g => string.Equals(g.Name, game, StringComparison.OrdinalIgnoreCase))
                              ?? s.Games.FirstOrDefault(g => game != null && g.Exe.StartsWith(game, StringComparison.OrdinalIgnoreCase));
                var profile = binding == null ? null : s.ProfileOf(binding);
                if (profile == null || profile.BuiltIn)
                    return new { ok = false, message = "Con questo gioco le ventole sono in automatico: scegli un altro profilo (es. Gaming) nella pagina Giochi e App." };
                if (!profile.Groups.TryGetValue(group, out var rule) || rule.Mode == FanMode.Bios)
                    return new { ok = false, message = $"Nel profilo {profile.Name} le ventole {group.ToUpperInvariant()} sono in automatico: scegli un'altra velocità nella pagina Ventole." };
                if (rule.Mode == FanMode.Fixed) rule.Fixed = Math.Min(100, rule.Fixed + 10);
                else foreach (var p in rule.Points) p.P = Math.Min(100, p.P + 10);
                _store.Save();
                SendSettings();
                Log.Write($"Registro scatti: ventole {group} +10% nel profilo {profile.Name}");
                return new { ok = true, message = $"Ventole {group.ToUpperInvariant()} +10% nel profilo {profile.Name}." };
            });
        }
        return new { ok = false, message = "Azione sconosciuta." };
    }

    // ---------- RGB ----------

    private static RgbSettings CloneRgb(RgbSettings s) =>
        JsonSerializer.Deserialize<RgbSettings>(JsonSerializer.Serialize(s, Json.Options), Json.Options)!;

    private static string BoardName()
    {
        try
        {
            using var q = new System.Management.ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard");
            return q.Get().Cast<System.Management.ManagementObject>().Select(o => o["Product"]?.ToString()).FirstOrDefault() ?? "";
        }
        catch { return ""; }
    }

    private readonly StressTest _stress = new();

    // ---------- overlay ----------

    private bool OverlayWanted()
    {
        var o = _store.Current.Overlay;
        // A static HUD is exactly what burns in: hide it while the screen is being protected.
        return o.Enabled && _oled.Stage == OledStage.Active && (!o.OnlyInGame || _lastActive?.Reason == "game" || AutoGameDetected);
    }

    // A game not linked in the Games page still counts when it draws fullscreen in the foreground,
    // so the overlay works right after install. Kept for a few seconds to ride out brief focus changes.
    private DateTime _autoGameSeen;
    private bool AutoGameDetected => (DateTime.UtcNow - _autoGameSeen).TotalSeconds < 4;

    private void TrackAutoGame(FpsReading? reading)
    {
        if (reading == null || reading.Current <= 0) return;
        var fg = FpsMonitor.ForegroundPid();
        // Dragging the overlay or opening GameFans shouldn't make it disappear.
        if (fg == Environment.ProcessId) { if (AutoGameDetected) _autoGameSeen = DateTime.UtcNow; return; }
        if (FpsMonitor.IsFullscreenForeground(reading.Pid)) _autoGameSeen = DateTime.UtcNow;
    }

    /// <summary>A game is running and the user asked GameFans to spare its resources.</summary>
    private bool LiteMode => _store.Current.GameSaver && (_lastActive?.Reason == "game" || AutoGameDetected);
    private bool _liteSent;

    private void OverlayTick()
    {
        var o = _store.Current.Overlay;
        var lite = LiteMode;
        _stutters.Lite = lite;
        _rgb.Lite = lite;
        if (lite != _liteSent) { _liteSent = lite; Send("lite", new { on = lite }); }
        // Frame timing is needed by the overlay and, during games, by the stutter log.
        // An unlinked game is measured too, just enough to recognise it.
        var wantFps = o.Enabled || (_store.Current.StutterLog && _lastActive?.Reason == "game") || ProbeForGame();
        if (wantFps && !_fps.Running) _fps.Start();
        if (!wantFps && _fps.Running) _fps.Stop();

        if (_fps.Running) _fps.Flush();
        var reading = _fps.Running ? _fps.Read(_lastActive?.GameExe) : null;
        var st = _lastState;
        TrackAutoGame(reading);
        SuggestTick(reading);
        var data = BuildOverlayData(st, reading);
        if (_store.Current.StutterLog && _fps.Running && (o.Enabled || _lastActive?.Reason == "game"))
        {
            try { _stutters.Tick(st, reading, _fps, _lastActive?.Game ?? reading?.Process, FpsMonitor.ForegroundPid()); }
            catch (Exception ex) { Log.Write("Analisi scatti: " + ex.Message); }
        }

        if (OverlayWanted())
        {
            if (_overlay == null)
            {
                _overlay = new OverlayForm();
                _overlay.Moved += p => Mutate(s => { s.Overlay.X = p.X; s.Overlay.Y = p.Y; });
                _overlay.ResetMinRequested += () => _fps.ResetMin();
                _overlay.Apply(o);
                _overlay.Show();
            }
            else if (!_overlay.Visible) _overlay.Show();
            _overlay.ShowData(data);
            _lastOverlayData = data;
        }
        else if (_overlay is { Visible: true }) _overlay.Hide();
        UpdateGraphTimer();

        if (_webReady && Visible && WindowState != FormWindowState.Minimized)
        {
            Send("fps", new { fps = reading?.Current, min = reading?.Min, process = reading?.Process, running = _fps.Running, error = _fps.Error, shown = _overlay?.Visible ?? false, linked = _lastActive?.Reason == "game" });
            if (_overlayPageOpen) SendOverlayPreview(data);
        }
    }

    // The frame-time graph can be redrawn faster than everything else (GraphHz):
    // between two full updates only the frame data changes.
    private readonly System.Windows.Forms.Timer _graphTimer = new() { Interval = 100 };
    private OverlayData? _lastOverlayData;

    private void UpdateGraphTimer()
    {
        var o = _store.Current.Overlay;
        // A 60 Hz graph repaints a layered window 60 times a second: 30 is enough to look smooth.
        var hz = Math.Clamp(o.GraphHz, 2, LiteMode ? 30 : 60);
        var want = hz > 2 && (o.ShowGraph || o.ShowFrameTime) && _overlay is { Visible: true } && _fps.Running;
        if (want)
        {
            var interval = Math.Max(1, 1000 / hz);
            if (_graphTimer.Interval != interval) _graphTimer.Interval = interval;
            if (!_graphTimer.Enabled) _graphTimer.Start();
        }
        else if (_graphTimer.Enabled) _graphTimer.Stop();
    }

    private void GraphTick()
    {
        if (_overlay is not { Visible: true } || _lastOverlayData == null || !_fps.Running) return;
        _fps.Flush();
        var r = _fps.Read(_lastActive?.GameExe);
        if (r == null) return;
        _overlay.ShowData(_lastOverlayData with
        {
            FrameTimes = r.FrameTimes, FrameStamps = r.FrameStamps, GraphEndMs = r.GraphEndMs, FrameTimeMs = r.FrameTimeMs,
        });
    }

    private bool _overlayPageOpen;
    private int _gameRamPid;
    private double? _gameRamMb;
    private DateTime _gameRamAt;

    private OverlayData BuildOverlayData(EngineState? st, FpsReading? reading)
    {
        // Memory of the measured game process, refreshed once a second.
        if (reading != null && (reading.Pid != _gameRamPid || (DateTime.UtcNow - _gameRamAt).TotalSeconds >= 1))
        {
            _gameRamPid = reading.Pid;
            _gameRamAt = DateTime.UtcNow;
            try { using var p = Process.GetProcessById(reading.Pid); _gameRamMb = p.WorkingSet64 / 1048576.0; }
            catch { _gameRamMb = null; }
        }
        var x = st?.Extra;
        return new OverlayData
        {
            GpuTemp = st?.GpuTemp, GpuLoad = st?.GpuLoad, GpuClock = x?.GpuClock, GpuMemClock = x?.GpuMemClock,
            VramUsedMb = x?.VramUsedMb, GpuPowerW = st?.GpuPower, GpuPowerPct = x?.GpuPowerPercent, GpuFanPct = x?.GpuFanPercent,
            CpuTemp = st?.CpuTemp, CpuLoad = st?.CpuLoad, CpuClock = x?.CpuClock, CpuPowerW = st?.CpuPower,
            RamUsedGb = x?.RamUsedGb, GameRamMb = reading != null ? _gameRamMb : null,
            Fps = reading?.Current, FpsMin = reading?.Min, FrameTimeMs = reading?.FrameTimeMs,
            FrameTimes = reading?.FrameTimes ?? Array.Empty<double>(),
            FrameStamps = reading?.FrameStamps ?? Array.Empty<double>(), GraphEndMs = reading?.GraphEndMs ?? 0,
            GpuName = st?.GpuName ?? "GPU", CpuName = st?.CpuName ?? "CPU",
        };
    }

    /// <summary>The Overlay page shows the real renderer's output, so the preview is exact.</summary>
    private void SendOverlayPreview(OverlayData data)
    {
        try
        {
            var cfg = _store.Current.Overlay;
            var size = OverlayPainter.PreferredSize(cfg);
            using var bmp = OverlayPainter.Render(cfg, data, size.Width, size.Height);
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            Send("overlayPreview", new { image = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray()), width = size.Width, height = size.Height });
        }
        catch (Exception ex) { Log.Write("Anteprima overlay: " + ex.Message); }
    }

    private void ApplyOverlaySettings()
    {
        // Called on the UI thread after settings change.
        _overlay?.Apply(_store.Current.Overlay);
        OverlayTick();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyOverlay)   // WM_HOTKEY: Ctrl+Shift+F
            Mutate(s => s.Overlay.Enabled = !s.Overlay.Enabled);
        if (m.Msg == 0x00FF) _oled.NoteInput();   // WM_INPUT: mouse or keyboard used
        base.WndProc(ref m);
    }

    /// <summary>
    /// Installs a downloaded update by itself, but only when a short restart can't hurt:
    /// no game running, no thermal emergency and the user isn't working in the window.
    /// </summary>
    private void TryAutoApply()
    {
        if (_exiting || !_updater.HasPending || !_store.Current.AutoUpdate || !_updater.AutoApplyAllowed || _stress.Running) return;
        var a = _lastActive;
        if (a == null || a.Reason is "game" or "failsafe") return;
        if (_oled.Locked) return;   // the new instance wouldn't know, and the screen would light up again
        var userInWindow = Visible && WindowState != FormWindowState.Minimized && ActiveForm == this;
        if (userInWindow) return;

        // If Windows blocks the updater, stay running: the user gets told in the window.
        if (!_updater.CanApply()) return;
        Log.Write($"Aggiornamento automatico a {_updater.PendingVersion}");
        _exiting = true;
        var toTray = !Visible || WindowState == FormWindowState.Minimized;
        Shutdown(applyUpdateNow: true, restartInTray: toTray);
        Application.Exit();
    }

    private static Icon LoadIcon()
    {
        using var s = typeof(MainForm).Assembly.GetManifestResourceStream("GameFans.app.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    protected override void SetVisibleCore(bool value)
    {
        // Start in the tray when launched at logon.
        if (_startHidden && !IsHandleCreated)
        {
            CreateHandle();
            value = false;
            _ = InitWebAsync();
        }
        base.SetVisibleCore(value);
    }

    protected override async void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar();
        if (!OledGuard.ListenForInput(Handle))
            Log.Write("Protezione OLED: impossibile ascoltare mouse e tastiera");
        // Ctrl+Shift+F toggles the overlay, also while in game.
        if (!RegisterHotKey(Handle, HotkeyOverlay, 0x0002 | 0x0004 | 0x4000, (uint)Keys.F))
            Log.Write("Scorciatoia Ctrl+Shift+F già in uso da un altro programma");
        if (!_startHidden) await InitWebAsync();
    }


    private Task? _initTask;
    private Task InitWebAsync() => _initTask ??= InitWebCoreAsync();

    private async Task InitWebCoreAsync()
    {
        try
        {
            var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameFans.WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
            core.SetVirtualHostNameToFolderMapping("app.gamefans", Path.Combine(AppContext.BaseDirectory, "wwwroot"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.WebMessageReceived += OnWebMessage;
            core.NewWindowRequested += (_, a) => { a.Handled = true; OpenUrl(a.Uri); };
            core.Navigate("https://app.gamefans/index.html");
        }
        catch (Exception ex)
        {
            Log.Write("WebView2: " + ex);
            MessageBox.Show("Impossibile avviare l'interfaccia (WebView2): " + ex.Message, "GameFans", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------- messaging ----------

    private void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) BeginInvoke(a); else a();
    }

    private void Send(string type, object? data, string? id = null)
    {
        var json = JsonSerializer.Serialize(new { type, id, data }, Json.Options);
        Ui(() => { if (_webReady) _web.CoreWebView2?.PostWebMessageAsJson(json); });
    }

    private void SendSettings()
    {
        // Must run on engine thread (settings are owned by it).
        var s = _store.Current;
        var icons = s.Games.ToDictionary(g => g.Exe, g => IconCache.Get(g.Path), StringComparer.OrdinalIgnoreCase);
        var json = JsonSerializer.Serialize(new { type = "settings", data = new { settings = s, icons } }, Json.Options);
        Ui(() =>
        {
            if (_webReady) _web.CoreWebView2?.PostWebMessageAsJson(json);
            RebuildTrayMenu();
            ApplyOverlaySettings();
        });
    }

    private void Mutate(Action<AppSettings> change)
    {
        _engine.Post(() =>
        {
            change(_store.Current);
            _store.Save();
            SendSettings();
        });
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement msg;
        try { msg = JsonDocument.Parse(e.WebMessageAsJson).RootElement; }
        catch { return; }
        var cmd = msg.GetProperty("cmd").GetString();
        var id = msg.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        JsonElement P(string name) => msg.GetProperty(name);

        try
        {
            switch (cmd)
            {
                case "ready":
                    _webReady = true; Send("active", new { active = ActiveForm == this }); Send("lite", new { on = _liteSent });
                    Send("app", new { version = _updater.CurrentVersion, repo = Updater.RepoUrl, admin = Elevation.IsAdmin(), driver = Driver.PawnIoInstalled(), dataDir = SettingsStore.Dir, writeError = SettingsStore.WriteError });
                    Send("update", _updater.Status);
                    Send("rgb", _rgb.Status);
                    SendScreens();
                    Send("suggest", _suggested);
                    _engine.Post(SendSettings);
                    break;

                case "saveProfile":
                    var prof = Json.Deserialize<Profile>(P("profile"))!;
                    // Undoing a deletion puts the profile back where it was.
                    var at = msg.TryGetProperty("index", out var ix) ? ix.GetInt32() : int.MaxValue;
                    Mutate(s =>
                    {
                        var i = s.Profiles.FindIndex(p => p.Id == prof.Id);
                        if (i >= 0)
                        {
                            if (s.Profiles[i].BuiltIn) return;
                            s.Profiles[i] = prof;
                        }
                        else s.Profiles.Insert(Math.Clamp(at, 1, s.Profiles.Count), prof);
                    });
                    break;

                case "deleteProfile":
                    var delId = P("id").GetString();
                    Mutate(s =>
                    {
                        if (s.Profiles.FirstOrDefault(p => p.Id == delId) is { BuiltIn: false } p) s.Profiles.Remove(p);
                        if (s.Profiles.Any(p => p.Id == delId)) return;   // built in: still there
                        if (s.DefaultProfileId == delId) s.DefaultProfileId = "bios";
                        if (s.GameProfileId == delId) s.GameProfileId = s.Profiles.Any(p => p.Id == "gaming") ? "gaming" : "bios";
                        foreach (var g in s.Games.Where(g => g.ProfileId == delId)) g.ProfileId = "";
                    });
                    break;

                case "setDefaultProfile":
                    var defId = P("id").GetString()!;
                    Mutate(s => { if (s.Profiles.Any(p => p.Id == defId)) s.DefaultProfileId = defId; });
                    break;

                case "saveGames":
                    var games = Json.Deserialize<List<GameBinding>>(P("games"))!;
                    Mutate(s => s.Games = games.Where(g => !string.IsNullOrWhiteSpace(g.Exe)).ToList());
                    if (_suggested != null && games.Any(g => Same(g.Exe, _suggested.Exe))) SetSuggestion(null);
                    break;

                case "ignoreGame":
                    var ignored = P("exe").GetString();
                    if (string.IsNullOrWhiteSpace(ignored)) break;
                    Mutate(s => { if (!s.IgnoredGames.Contains(ignored, StringComparer.OrdinalIgnoreCase)) s.IgnoredGames.Add(ignored); });
                    if (_suggested != null && Same(_suggested.Exe, ignored)) SetSuggestion(null);
                    break;

                case "setFan":
                    var fanId = P("id").GetString()!;
                    Mutate(s =>
                    {
                        if (msg.TryGetProperty("label", out var l))
                        {
                            var label = l.GetString()?.Trim();
                            if (string.IsNullOrEmpty(label)) s.FanLabels.Remove(fanId); else s.FanLabels[fanId] = label;
                        }
                        if (msg.TryGetProperty("group", out var g)) s.FanGroups[fanId] = g.GetString()!;
                        if (msg.TryGetProperty("hidden", out var h))
                        {
                            s.HiddenFans.Remove(fanId);
                            if (h.GetBoolean()) s.HiddenFans.Add(fanId);
                        }
                    });
                    break;

                case "setOptions":
                    var o = P("options");
                    Mutate(s =>
                    {
                        foreach (var prop in o.EnumerateObject())
                        {
                            switch (prop.Name)
                            {
                                case "setupDone": s.SetupDone = prop.Value.GetBoolean(); break;
                                case "gameProfileId":
                                    if (s.Profiles.Any(p => p.Id == prop.Value.GetString())) s.GameProfileId = prop.Value.GetString()!;
                                    break;
                                case "minimizeToTray": s.MinimizeToTray = prop.Value.GetBoolean(); break;
                                case "autoUpdate": s.AutoUpdate = prop.Value.GetBoolean(); break;
                                case "notifications": s.Notifications = prop.Value.GetBoolean(); break;
                                case "rampUpPerSec": s.RampUpPerSec = Math.Clamp(prop.Value.GetDouble(), 1, 100); break;
                                case "rampDownPerSec": s.RampDownPerSec = Math.Clamp(prop.Value.GetDouble(), 1, 100); break;
                                case "failsafeCpu": s.FailsafeCpu = Math.Clamp(prop.Value.GetDouble(), 70, 105); break;
                                case "failsafeGpu": s.FailsafeGpu = Math.Clamp(prop.Value.GetDouble(), 65, 95); break;
                                case "stutterLog": s.StutterLog = prop.Value.GetBoolean(); break;
                                case "gameSaver": s.GameSaver = prop.Value.GetBoolean(); break;
                                case "psuEfficiency": s.PsuEfficiency = Math.Clamp(prop.Value.GetInt32(), 50, 99); break;
                                case "energyPrice": s.EnergyPrice = Math.Clamp(prop.Value.GetDouble(), 0, 5); break;
                                case "hoursPerDay": s.HoursPerDay = Math.Clamp(prop.Value.GetDouble(), 0.5, 24); break;
                                case "gameExitDelaySec": s.GameExitDelaySec = Math.Clamp(prop.Value.GetInt32(), 0, 300); break;
                                case "startWithWindows":
                                    var want = prop.Value.GetBoolean();
                                    s.StartWithWindows = Autostart.Set(want) ? want : s.StartWithWindows;
                                    break;
                            }
                        }
                    });
                    break;

                case "resetEnergy":
                    _engine.ResetEnergyTrip();
                    break;

                case "identify":
                    _engine.Identify(P("id").GetString()!);
                    break;

                case "scanSteam":
                    Send("reply", await Task.Run(GameDiscovery.ScanSteam), id);
                    break;

                case "runningApps":
                    Send("reply", await Task.Run(GameDiscovery.RunningApps), id);
                    break;

                case "browseExe":
                    using (var dlg = new OpenFileDialog { Filter = "Eseguibili (*.exe)|*.exe", Title = "Seleziona l'eseguibile del gioco" })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            var path = dlg.FileName;
                            var name = FileVersionInfo.GetVersionInfo(path).ProductName;
                            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
                            Send("reply", new { exe = Path.GetFileName(path), path, name, icon = IconCache.Get(path) }, id);
                        }
                        else Send("reply", null, id);
                    }
                    break;

                case "checkUpdate":
                    await _updater.CheckAndDownloadAsync();
                    break;

                case "applyUpdate":
                    if (_updater.CanApply()) ExitApp(applyUpdateNow: true);
                    break;

                case "installDriver":
                    if (await Driver.InstallAsync(msg.TryGetProperty("reinstall", out var ri) && ri.GetBoolean())) Restart();
                    else Send("app", new { version = _updater.CurrentVersion, repo = Updater.RepoUrl, admin = Elevation.IsAdmin(), driver = false });
                    break;

                case "setOverlay":
                    var ov = P("options");
                    Mutate(s =>
                    {
                        var o = s.Overlay;
                        foreach (var prop in ov.EnumerateObject())
                        {
                            switch (prop.Name)
                            {
                                case "enabled": o.Enabled = prop.Value.GetBoolean(); break;
                                case "onlyInGame": o.OnlyInGame = prop.Value.GetBoolean(); break;
                                // Every "showXxx" switch maps to the ShowXxx property.
                                case var n when n.StartsWith("show") && prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                                    typeof(OverlaySettings).GetProperty(char.ToUpperInvariant(n[0]) + n[1..])?.SetValue(o, prop.Value.GetBoolean());
                                    break;
                                case "layout": o.Layout = prop.Value.GetString() == "panel" ? "panel" : "row"; break;
                                case "locked": o.Locked = prop.Value.GetBoolean(); break;
                                case "width": o.Width = Math.Clamp(prop.Value.GetInt32(), 60, 1200); break;
                                case "height": o.Height = Math.Clamp(prop.Value.GetInt32(), 16, 300); break;
                                case "depth": o.Depth = Math.Clamp(prop.Value.GetInt32(), 0, 100); break;
                                case "opacity": o.Opacity = Math.Clamp(prop.Value.GetInt32(), 20, 100); break;
                                case "graphHz": o.GraphHz = Math.Clamp(prop.Value.GetInt32(), 2, 60); break;
                                case "resetPosition":
                                    var wa = Screen.PrimaryScreen!.WorkingArea;
                                    o.X = wa.Left + 24; o.Y = wa.Top + 24;
                                    break;
                            }
                        }
                    });
                    break;

                case "setOled":
                    // Cloned: the change runs later, after the message document is gone.
                    SetOled(P("options").Clone());
                    break;

                case "brightnessPage":
                    LoadBrightness();
                    break;

                case "openSensorShop":
                    // A fixed address: the page can't ask to open anything else.
                    Process.Start(new ProcessStartInfo(SensorShopUrl) { UseShellExecute = true });
                    break;

                case "setBrightness":
                    // Cloned: the change runs later, after the message document is gone.
                    SetBrightness(P("options").Clone());
                    break;

                case "oledPage":
                    SendScreens();
                    break;

                case "oledNow":
                    _oled.ForceBlack();
                    OledTick();
                    break;

                case "setRgb":
                    var ro = P("options");
                    Mutate(s =>
                    {
                        foreach (var prop in ro.EnumerateObject())
                        {
                            if (prop.Name == "enabled") s.Rgb.Enabled = prop.Value.GetBoolean();
                            if (prop.Name == "sync") s.Rgb.Sync = prop.Value.GetBoolean();
                        }
                        _rgb.Apply(CloneRgb(s.Rgb));
                    });
                    break;

                case "setRgbZones":
                    // The UI sends the full settings of the zones it changed (all of them when in sync).
                    var zones = Json.Deserialize<List<RgbZoneSettings>>(P("zones")) ?? new();
                    Mutate(s =>
                    {
                        foreach (var z in zones)
                        {
                            z.Brightness = Math.Clamp(z.Brightness, 0, 100);
                            z.Speed = Math.Clamp(z.Speed, 1, 10);
                            z.LedCount = Math.Clamp(z.LedCount, 1, 1024);
                            var i = s.Rgb.Zones.FindIndex(x => x.Id == z.Id);
                            if (i >= 0) s.Rgb.Zones[i] = z; else s.Rgb.Zones.Add(z);
                        }
                        _rgb.Apply(CloneRgb(s.Rgb));
                    });
                    break;

                case "openLightingSettings":
                    Process.Start(new ProcessStartInfo("ms-settings:personalization-lighting") { UseShellExecute = true });
                    break;

                case "optScan":
                    var gamePaths = await _engine.Invoke(() => _store.Current.Games.Select(g => g.Path).OfType<string>().ToList());
                    Send("reply", await Task.Run(() => Optimizer.Scan(gamePaths)), id);
                    break;

                case "optFix":
                    var fixId = P("item").GetString() ?? "";
                    Send("reply", await Task.Run(() => Optimizer.Apply(fixId)), id);
                    break;

                case "optUndo":
                    var undoId = P("item").GetString() ?? "";
                    Send("reply", await Task.Run(() => Optimizer.Undo(undoId)), id);
                    break;

                case "dpcMeasure":
                    var dpcSeconds = Math.Clamp(P("seconds").GetInt32(), 5, 120);
                    Send("reply", await Task.Run(() => DpcMonitor.Measure(dpcSeconds)), id);
                    break;

                case "stutterLog":
                    Send("reply", _stutters.Events.OrderByDescending(e => e.When).ToList(), id);
                    break;

                case "stutterFix":
                    Send("reply", await RunStutterFix(P("code").GetString() ?? "", msg.TryGetProperty("game", out var gEl) ? gEl.GetString() : null), id);
                    break;

                case "clearStutters":
                    _stutters.Clear(msg.TryGetProperty("until", out var until) && until.TryGetDateTime(out var when) ? when.ToLocalTime() : null);
                    Send("reply", true, id);
                    break;

                case "overlayPage":
                    _overlayPageOpen = P("open").GetBoolean();
                    if (_overlayPageOpen) OverlayTick();
                    break;

                case "stressStart":
                    var testId = P("profileId").GetString();
                    var testProfile = _store.Current.Profiles.FirstOrDefault(p => p.Id == testId);
                    var problem = !string.IsNullOrEmpty(testId) && testProfile == null ? "Il profilo scelto non esiste più."
                        : _stress.Start(P("cpu").GetBoolean(), P("gpu").GetBoolean(), P("minutes").GetInt32(),
                            _lastState?.CpuTemp, _lastState?.GpuTemp, testProfile, P("autoStop").GetBoolean());
                    Send("reply", new { error = problem }, id);
                    Send("stress", _stress.Status);
                    break;

                case "stressStop":
                    _stress.Stop("Fermato da te.");
                    Send("stress", _stress.Status);
                    break;

                case "stressStatus":
                    Send("stress", _stress.Status);
                    break;

                case "resetFpsMin":
                    _fps.ResetMin();
                    break;

                case "openLogs":
                    Process.Start(new ProcessStartInfo(SettingsStore.Dir) { UseShellExecute = true });
                    break;

                case "openUrl":
                    OpenUrl(P("url").GetString());
                    break;

                case "sacState":
                    Send("reply", new { state = SmartAppControl.StateName(SmartAppControl.State()) }, id);
                    break;

                case "openSac":
                    // Only opens the Windows Security page: the user turns it off there, GameFans never changes it.
                    Process.Start(new ProcessStartInfo("windowsdefender://smartapp") { UseShellExecute = true });
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Comando UI '{cmd}' fallito: {ex}");
            if (id != null) Send("reply", null, id);
        }
    }

    private static void OpenUrl(string? url)
    {
        if (url != null && url.StartsWith("https://github.com/marco-broccio/GameFans", StringComparison.OrdinalIgnoreCase))
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnActiveChanged(ActiveInfo a, bool byGame)
    {
        _lastActive = a;
        Ui(() =>
        {
            _tray.Text = Trunc($"GameFans · {a.ProfileName}" + (a.Game != null ? $" ({a.Game})" : ""), 63);
            if (!_store.Current.Notifications) return;
            if (a.Reason == "failsafe")
                _tray.ShowBalloonTip(5000, "GameFans · Protezione termica", "Temperatura critica: ventole al 100%.", ToolTipIcon.Warning);
            else if (byGame && a.Game != null)
                _tray.ShowBalloonTip(3000, $"{a.Game} rilevato", $"Profilo: {a.ProfileName}", ToolTipIcon.Info);
        });
        Send("toast", a);
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    // ---------- tray ----------

    private void SetupTray()
    {
        _tray.Icon = Icon;
        _tray.Text = "GameFans";
        _tray.Visible = true;
        _tray.ContextMenuStrip = _trayMenu;
        _tray.DoubleClick += (_, _) => ShowWindow();
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
        _trayMenu.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
        _trayMenu.ForeColor = Color.White;
        RebuildTrayMenu();
    }

    private void RebuildTrayMenu()
    {
        _trayMenu.Items.Clear();
        _trayMenu.Items.Add("Apri GameFans", null, (_, _) => ShowWindow()).Font = new Font(_trayMenu.Font, FontStyle.Bold);
        _trayMenu.Items.Add(new ToolStripSeparator());
        var header = new ToolStripMenuItem("Quando non giochi") { Enabled = false };
        _trayMenu.Items.Add(header);
        foreach (var p in _store.Current.Profiles.ToList())
        {
            var pid = p.Id;
            var item = new ToolStripMenuItem(p.Name) { Checked = _store.Current.DefaultProfileId == pid };
            item.Click += (_, _) => Mutate(s => s.DefaultProfileId = pid);
            _trayMenu.Items.Add(item);
        }
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Esci (ventole al BIOS)", null, (_, _) => ExitApp(false));
    }

    private void ShowWindow()
    {
        _ = InitWebAsync();
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_webReady) Send("active", new { active = true });
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_webReady && !_exiting) Send("active", new { active = false });
    }

    public void BringToFrontFromOtherInstance() => Ui(ShowWindow);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && _store.Current.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (e.CloseReason == CloseReason.WindowsShutDown) _engine.EndEnergySession();
        Shutdown(false);
        base.OnFormClosing(e);
    }

    private void ExitApp(bool applyUpdateNow)
    {
        _exiting = true;
        Shutdown(applyUpdateNow);
        Application.Exit();
    }

    private void Restart()
    {
        _exiting = true;
        Shutdown(false);
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = true });
        Application.Exit();
    }

    private bool _shutdown;
    private void Shutdown(bool applyUpdateNow, bool restartInTray = false)
    {
        if (_shutdown) return;
        _shutdown = true;
        _tray.Visible = false;
        _overlayTimer.Stop();
        _graphTimer.Stop();
        _oledTimer.Stop();
        _scheduleTimer.Stop();
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        RemoveCovers();
        ScreenBlackout.Set(false);
        ScreenBlackout.HidePointer(false);
        RestoreBrightnessNow();
        LightSensor.Close();
        _stress.Dispose();
        try { UnregisterHotKey(Handle, HotkeyOverlay); } catch { }
        _overlay?.Close();
        _fps.Dispose();   // stops the ETW session
        _stutters.Dispose();
        _rgb.Dispose();   // animated zones are left on a static color
        _engine.Dispose(); // releases every fan back to BIOS control
        if (_updater.HasPending)
        {
            if (applyUpdateNow && !_updater.ApplyAndRestart(restartInTray))
            {
                // The update didn't start: come back instead of leaving the PC without GameFans.
                try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, restartInTray ? "--restart --tray" : "--restart") { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("Riavvio dopo aggiornamento fallito: " + ex.Message); }
            }
            else if (_store.Current.AutoUpdate) _updater.ApplyOnExit();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _trayMenu.Dispose();
            _updateTimer.Dispose();
            _autoApplyTimer.Dispose();
            _overlayTimer.Dispose();
            _graphTimer.Dispose();
            _oledTimer.Dispose();
            _scheduleTimer.Dispose();
            _overlay?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---------- window chrome ----------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void DarkTitleBar()
    {
        int on = 1;
        DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));          // immersive dark mode
        int caption = 0x00140C0A;                                          // BGR of #0A0C14
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));     // caption color (Win11)
        int backdrop = 2;
        DwmSetWindowAttribute(Handle, 38, ref backdrop, sizeof(int));    // Mica
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(20, 23, 34);
        private static readonly Color Hi = Color.FromArgb(40, 46, 70);
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuItemSelected => Hi;
        public override Color MenuItemBorder => Hi;
        public override Color MenuBorder => Color.FromArgb(50, 56, 80);
        public override Color SeparatorDark => Color.FromArgb(50, 56, 80);
        public override Color SeparatorLight => Bg;
        public override Color CheckBackground => Color.FromArgb(0, 120, 140);
        public override Color CheckSelectedBackground => Color.FromArgb(0, 150, 170);
    }
}
