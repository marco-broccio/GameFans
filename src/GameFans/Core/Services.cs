using System.Diagnostics;
using System.Security.Principal;
using Velopack;
using Velopack.Sources;

namespace GameFans.Core;

public sealed record UpdateStatus(string Current, string State, string? Available, int Progress, string? Error, bool Installed);

/// <summary>Velopack auto-update from GitHub Releases.</summary>
public sealed class Updater
{
    public const string RepoUrl = "https://github.com/marco-broccio/GameFans";
    private readonly UpdateManager _mgr = new(new GithubSource(RepoUrl, null, false));
    private UpdateInfo? _pending;

    public event Action<UpdateStatus>? Changed;
    public UpdateStatus Status { get; private set; }

    public Updater()
    {
        Status = new UpdateStatus(CurrentVersion, _mgr.IsInstalled ? "idle" : "dev", null, 0, null, _mgr.IsInstalled);
    }

    public string CurrentVersion => _mgr.CurrentVersion?.ToString()
        ?? typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private void Set(UpdateStatus s) { Status = s; Changed?.Invoke(s); }

    public async Task CheckAndDownloadAsync()
    {
        if (!_mgr.IsInstalled) { Set(Status with { State = "dev" }); return; }
        if (Status.State is "checking" or "downloading") return;
        try
        {
            Set(Status with { State = "checking", Error = null });
            var info = await _mgr.CheckForUpdatesAsync();
            if (info == null) { Set(Status with { State = "uptodate", Available = null }); return; }

            var ver = info.TargetFullRelease.Version.ToString();
            Set(Status with { State = "downloading", Available = ver, Progress = 0 });
            await _mgr.DownloadUpdatesAsync(info, p => Set(Status with { Progress = p }));
            _pending = info;
            Set(Status with { State = "ready", Progress = 100 });
            Log.Write($"Aggiornamento {ver} scaricato");
        }
        catch (Exception ex)
        {
            Log.Write("Aggiornamento fallito: " + ex.Message);
            Set(Status with { State = "error", Error = ex.Message });
        }
    }

    public bool HasPending => _pending != null;

    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();

    public void ApplyAndRestart(bool startInTray)
    {
        if (_pending == null) return;
        Log.Write($"Installazione aggiornamento {PendingVersion} con riavvio");
        var args = startInTray ? new[] { "--updated", "--tray" } : new[] { "--updated" };
        _mgr.ApplyUpdatesAndRestart(_pending.TargetFullRelease, args);
    }

    /// <summary>Install the pending update silently once the app exits.</summary>
    public void ApplyOnExit()
    {
        if (_pending != null) _mgr.WaitExitThenApplyUpdates(_pending.TargetFullRelease, silent: true, restart: false);
    }
}

public static class Elevation
{
    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RelaunchElevated(string[] args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a)),
            });
            return true;
        }
        catch { return false; }
    }
}

/// <summary>PawnIO is the signed kernel driver LibreHardwareMonitor uses for Super I/O access.</summary>
public static class Driver
{
    public static bool PawnIoInstalled()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
        return key != null;
    }

    /// <summary>Installs PawnIO with winget (visible console). Returns true on success.</summary>
    public static async Task<bool> InstallAsync()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("winget",
                "install --id namazso.PawnIO -e --accept-source-agreements --accept-package-agreements")
            { UseShellExecute = true });
            if (p == null) return false;
            await p.WaitForExitAsync();
            return PawnIoInstalled();
        }
        catch (Exception ex)
        {
            Log.Write("Installazione PawnIO: " + ex.Message);
            Process.Start(new ProcessStartInfo("https://pawnio.eu") { UseShellExecute = true });
            return false;
        }
    }
}

/// <summary>Start with Windows through a scheduled task (runs elevated without a UAC prompt).</summary>
public static class Autostart
{
    private const string TaskName = "GameFans";

    public static bool Set(bool enable)
    {
        try
        {
            if (!enable) return Run($"/Delete /TN \"{TaskName}\" /F") || true;

            var user = WindowsIdentity.GetCurrent().Name;
            var exe = Environment.ProcessPath!;
            var xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo><Description>GameFans - controllo ventole per giochi</Description></RegistrationInfo>
                  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(user)}</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>
                  <Principals><Principal id="Author"><UserId>{Esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Priority>5</Priority>
                  </Settings>
                  <Actions Context="Author"><Exec><Command>{Esc(exe)}</Command><Arguments>--tray</Arguments></Exec></Actions>
                </Task>
                """;
            var tmp = Path.Combine(Path.GetTempPath(), "gamefans-task.xml");
            File.WriteAllText(tmp, xml, System.Text.Encoding.Unicode);
            var ok = Run($"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F");
            File.Delete(tmp);
            return ok;
        }
        catch (Exception ex)
        {
            Log.Write("Autostart: " + ex.Message);
            return false;
        }
    }

    private static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? s;

    private static bool Run(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        p!.WaitForExit(10000);
        if (p.ExitCode != 0) Log.Write("schtasks " + args + ": " + p.StandardError.ReadToEnd());
        return p.ExitCode == 0;
    }
}
