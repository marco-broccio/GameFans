using System.Diagnostics;
using GameFans.Core;

namespace GameFans;

/// <summary>Notices a fullscreen game that isn't linked yet, so the window can offer to add it.</summary>
public sealed partial class MainForm
{
    private sealed record GameSuggestion(string Exe, string Name, string? Path, string? Icon);

    /// <summary>How long a program must stay fullscreen before it is worth asking.</summary>
    private const int SuggestAfterSec = 20;

    // Fullscreen programs that draw like a game but aren't one (browsers are already skipped by FpsMonitor).
    private static readonly HashSet<string> VideoPlayers = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "mpc-hc64", "mpc-hc", "mpc-be64", "PotPlayerMini64", "mpv", "Kodi", "Video.UI", "Microsoft.Media.Player",
        "wmplayer", "POWERPNT", "mstsc", "vmconnect", "obs64",
    };

    private GameSuggestion? _suggested;
    private bool _suggestAnnounced;
    private int _candidatePid;
    private DateTime _candidateSince, _probeUntil;
    private (int Pid, string Name) _foregroundName;

    private string NameOf(int pid)
    {
        if (_foregroundName.Pid == pid) return _foregroundName.Name;
        var name = "";
        try { using var p = Process.GetProcessById(pid); name = p.ProcessName; } catch { }
        _foregroundName = (pid, name);
        return name;
    }

    /// <summary>
    /// True while something that may be an unlinked game is fullscreen: only then frames are counted for it.
    /// Kept for a few seconds, so a quick Alt+Tab doesn't restart the measurement.
    /// </summary>
    private bool ProbeForGame()
    {
        var now = DateTime.UtcNow;
        if (_lastActive?.Reason == "game") return false;
        var pid = FpsMonitor.ForegroundPid();
        if (pid != 0 && pid != Environment.ProcessId && FpsMonitor.IsFullscreenForeground(pid)
            && NameOf(pid) is { Length: > 0 } name && !FpsMonitor.IsKnownApp(name) && !VideoPlayers.Contains(name))
            _probeUntil = now.AddSeconds(10);
        return now < _probeUntil;
    }

    private void SuggestTick(FpsReading? reading)
    {
        var now = DateTime.UtcNow;
        var playing = AutoGameDetected && _lastActive?.Reason != "game" && reading != null && FpsMonitor.IsFullscreenForeground(reading.Pid);
        if (!playing)
        {
            _candidatePid = 0;
            // Asked once the game is out of the way: Windows hides notifications over a fullscreen game.
            if (_suggested != null && !_suggestAnnounced && !AutoGameDetected && _lastActive?.Reason != "game")
            {
                _suggestAnnounced = true;
                if (_store.Current.Notifications)
                    _tray.ShowBalloonTip(5000, $"Vuoi collegare {_suggested.Name}?", "Apri GameFans per dargli il profilo dei giochi.", ToolTipIcon.Info);
            }
            return;
        }
        if (_candidatePid != reading!.Pid) { _candidatePid = reading.Pid; _candidateSince = now; return; }
        if ((now - _candidateSince).TotalSeconds < SuggestAfterSec) return;

        var process = NameOf(reading.Pid);
        var exe = process + ".exe";
        if (process.Length == 0 || VideoPlayers.Contains(process) || string.Equals(_suggested?.Exe, exe, StringComparison.OrdinalIgnoreCase)) return;
        var s = _store.Current;
        if (s.Games.ToList().Any(g => Same(g.Exe, exe)) || s.IgnoredGames.ToList().Any(x => Same(x, exe))) return;

        string? path = null, title = null;
        try
        {
            using var p = Process.GetProcessById(reading.Pid);
            path = p.MainModule?.FileName;
            title = p.MainWindowTitle;
        }
        catch { }   // anti-cheats may refuse: the name of the process is enough
        string? product = null;
        try { if (path != null) product = FileVersionInfo.GetVersionInfo(path).ProductName; } catch { }
        var name = new[] { title, product, process }.First(x => !string.IsNullOrWhiteSpace(x))!.Trim();
        SetSuggestion(new GameSuggestion(exe, name, path, IconCache.Get(path)));
        Log.Write($"Gioco non collegato: {exe}");
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void SetSuggestion(GameSuggestion? suggestion)
    {
        _suggested = suggestion;
        _suggestAnnounced = false;
        Send("suggest", suggestion);
    }
}
