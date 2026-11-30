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

    /// <summary>
    /// Checks, before the app shuts down, that Windows lets Update.exe run. Smart App Control
    /// can block it; without this check the app would close and never come back.
    /// </summary>
    public bool CanApply()
    {
        var exe = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Environment.ProcessPath)!) ?? "", "Update.exe");
        if (!File.Exists(exe)) return true;   // unusual layout: let Velopack try
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "--help")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            p?.WaitForExit(5000);
            return true;
        }
        catch (Exception ex) when (SmartAppControl.IsBlock(ex))
        {
            MarkBlocked(ex);
            return false;
        }
        catch (Exception ex)
        {
            Log.Write("Verifica Update.exe: " + ex.Message);
            return true;
        }
    }

    /// <summary>Returns false when Windows blocked the update; the app must then restart itself.</summary>
    public bool ApplyAndRestart(bool startInTray)
    {
        if (_pending == null) return true;
        Log.Write($"Installazione aggiornamento {PendingVersion} con riavvio");
        var args = startInTray ? new[] { "--updated", "--tray" } : new[] { "--updated" };
        try
        {
            _mgr.ApplyUpdatesAndRestart(_pending.TargetFullRelease, args);
            return true;
        }
        catch (Exception ex)
        {
            if (SmartAppControl.IsBlock(ex)) MarkBlocked(ex);
            else Log.Write("Installazione aggiornamento fallita: " + ex.Message);
            return false;
        }
    }

    /// <summary>Version Windows refused to install (Smart App Control), so it isn't retried by itself.</summary>
    public string? BlockedVersion { get; set; }
    public event Action<string>? Blocked;

    private void MarkBlocked(Exception ex)
    {
        var ver = PendingVersion ?? "";
        Log.Write($"Aggiornamento {ver} bloccato da Windows (Smart App Control {SmartAppControl.StateName(SmartAppControl.State())}): {ex.Message}");
        BlockedVersion = ver;
        Set(Status with { State = "blocked", Error = ex.Message });
        Blocked?.Invoke(ver);
    }

    /// <summary>Automatic installs are skipped for a blocked version while Smart App Control is still on.</summary>
    public bool AutoApplyAllowed => BlockedVersion == null || BlockedVersion != PendingVersion || !SmartAppControl.Enforcing;

    /// <summary>Install the pending update silently once the app exits.</summary>
    public void ApplyOnExit()
    {
        if (_pending != null) _mgr.WaitExitThenApplyUpdates(_pending.TargetFullRelease, silent: true, restart: false);
    }
}

/// <summary>Windows 11 Smart App Control: blocks programs that aren't signed or known to Microsoft. Read-only.</summary>
public static class SmartAppControl
{
    /// <summary>0 = off, 1 = on, 2 = evaluation, null = not present (Windows 10, older builds).</summary>
    public static int? State()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy");
            return k?.GetValue("VerifiedAndReputablePolicyState") is int v ? v : null;
        }
        catch { return null; }
    }

    public static string StateName(int? s) => s switch { 0 => "off", 1 => "on", 2 => "eval", _ => "none" };

    /// <summary>On or in evaluation (evaluation can block too).</summary>
    public static bool Enforcing => State() is 1 or 2;

    /// <summary>
    /// 4551 = blocked by an Application Control policy, 1260 = blocked by group policy,
    /// 225 = flagged as a virus. Looks through inner exceptions and HRESULTs.
    /// </summary>
    public static bool IsBlock(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            var code = e is System.ComponentModel.Win32Exception w ? w.NativeErrorCode
                : (e.HResult & 0xFFFF0000) == 0x80070000 ? e.HResult & 0xFFFF : 0;
            if (code is 4551 or 1260 or 225) return true;
        }
        return false;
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

    /// <summary>Driver state for the log: installed, service status and driver file version.</summary>
    public static string Describe()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (key == null) return "PawnIO non installato.";
            var image = (key.GetValue("ImagePath") as string ?? "").Replace(@"\SystemRoot", Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);
            if (image.StartsWith(@"\??\")) image = image[4..];
            var ver = File.Exists(image) ? FileVersionInfo.GetVersionInfo(image).FileVersion : "file mancante";
            string status;
            try
            {
                using var q = new System.Management.ManagementObjectSearcher("SELECT State FROM Win32_SystemDriver WHERE Name='PawnIO'");
                status = q.Get().Cast<System.Management.ManagementObject>().Select(o => o["State"]?.ToString()).FirstOrDefault() ?? "non trovato";
            }
            catch (Exception ex) { status = "stato sconosciuto (" + ex.Message + ")"; }
            return $"PawnIO installato, servizio {status}, versione driver {ver}.";
        }
        catch (Exception ex) { return "PawnIO: " + ex.Message; }
    }

    /// <summary>
    /// Installs PawnIO with winget (visible console). <paramref name="reinstall"/> forces a fresh install
    /// over an existing one that doesn't respond. Returns true on success.
    /// </summary>
    public static async Task<bool> InstallAsync(bool reinstall = false)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("winget",
                "install --id namazso.PawnIO -e --accept-source-agreements --accept-package-agreements" + (reinstall ? " --force" : ""))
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
